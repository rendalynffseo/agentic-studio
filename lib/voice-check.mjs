#!/usr/bin/env node
// Human-voice check for homepage articles and blog posts.
// It flags patterns readers recognise as machine-written (stock phrases, recap endings, monotone
// sentences, repeated openings, em-dash overuse) and lists every line to rewrite.
// It cannot prove who wrote a text and makes no claim about AI detectors.
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import crypto from 'node:crypto';
import {scanSite, pageRegions, countWords, htmlText} from './seo-indexing.mjs';

const workspaceRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

/**
 * What the website looked like before a "keep existing pages" task started, so untouched older pages are not
 * judged on the task's behalf: the saved file snapshot (artifacts/website-baseline.json) and the shared website folder.
 */
export function taskBaseline(job, brief = {}) {
  if ((brief.homepage_scope ?? 'build') !== 'preserve') return null;
  let files = null, folder = null;
  try { files = JSON.parse(fs.readFileSync(path.join(job, 'artifacts', 'website-baseline.json'), 'utf8')).files || null; } catch {}
  if (typeof brief.website_folder === 'string' && brief.website_folder) {
    const candidate = path.resolve(workspaceRoot, brief.website_folder);
    if (fs.existsSync(candidate)) folder = candidate;
  }
  return files || folder ? {files, folder} : null;
}

function unchangedSinceBaseline(baseline, file, html) {
  if (!baseline) return false;
  const hash = crypto.createHash('sha1').update(Buffer.from(html, 'utf8')).digest('hex');
  const known = baseline.files && Object.entries(baseline.files).find(([rel]) => rel.toLowerCase() === file.toLowerCase());
  if (known && String(known[1]).toLowerCase() === hash) return true;
  if (baseline.folder) {
    const previous = path.join(baseline.folder, file);
    if (fs.existsSync(previous)) {
      const text = h => htmlText(pageRegions(h).main).replace(/\s+/g, ' ').trim();
      return text(fs.readFileSync(previous, 'utf8')) === text(html);
    }
  }
  return false;
}

export const VOICE_RULES = 'templates/WRITING-VOICE.md';
export const DEFAULT_WORD_TARGET = 4500;

// Phrases that almost never appear in natural human copy: any use fails the check.
const BANNED = [
  ["in today's fast-paced", /\bin today['’]s fast[- ]paced\b/giu],
  ["in today's digital age/world/landscape", /\bin today['’]s (?:digital|modern|online) (?:age|world|landscape|era)\b/giu],
  ['ever-evolving / ever-changing landscape', /\bever[- ](?:evolving|changing) (?:world|landscape|industry)\b|\bin the ever[- ]evolving\b/giu],
  ['delve', /\bdelv(?:e|es|ed|ing)\b/giu],
  ['tapestry', /\btapestr(?:y|ies)\b/giu],
  ['look no further', /\blook no further\b/giu],
  ['embark on a journey', /\bembark(?:s|ed|ing)? on (?:a|an|your|this|the) [\w-]*\s?journey\b/giu],
  ['unlock the potential/power/secrets', /\bunlock(?:s|ing)? (?:the|your) (?:full )?(?:potential|power|secrets?)\b/giu],
  ['harness the power', /\bharness(?:es|ing)? the power\b/giu],
  ['a testament to', /\ba testament to\b/giu],
  ['navigate the complexities / world of', /\bnavigat(?:e|es|ing) the (?:complexities|intricacies|world|landscape|maze)\b/giu],
  ["whether you're a seasoned …", /\bwhether you['’]re a seasoned\b/giu],
  ['game-changer', /\bgame[- ]changer\b/giu],
  ['take it to the next level', /\b(?:take|takes|taking) (?:it|your [\w-]+(?: [\w-]+)?) to the next level\b/giu],
  ['unleash', /\bunleash(?:es|ed|ing)?\b/giu],
  ['in the realm of', /\b(?:in|within) the realm of\b/giu],
  ["it's important/worth noting", /\bit(?:['’]s| is) (?:important|worth|crucial|essential) (?:to note|noting)\b/giu],
  ['rest assured', /\brest assured\b/giu],
  ['buckle up', /\bbuckle up\b/giu],
  ['without further ado', /\bwithout further ado\b/giu],
  ["let's dive in / dive deep", /\blet['’]s dive\b|\bdive (?:deep|right) in(?:to)?\b|\bdeep dive\b/giu],
  ['in conclusion / in summary / to sum up', /\b(?:in conclusion|in summary|to sum (?:it )?up|all in all)\b/giu],
  ['serves as a beacon / stands as a', /\bbeacon of\b|\bstands as a (?:testament|beacon|symbol)\b/giu],
  ['symphony of', /\bsymphony of\b/giu],
  ['nestled', /\bnestled\b/giu],
  ['a plethora / a myriad of', /\ba (?:plethora|myriad) of\b/giu],
];

// Common marketing filler: fine once in a while, a problem in bulk.
const OVERUSED = [
  ['seamless(ly)', /\bseamless(?:ly)?\b/giu], ['robust', /\brobust\b/giu], ['leverage', /\bleverag(?:e|es|ed|ing)\b/giu],
  ['utilize', /\butili[sz](?:e|es|ed|ing)\b/giu], ['cutting-edge', /\bcutting[- ]edge\b/giu], ['state-of-the-art', /\bstate[- ]of[- ]the[- ]art\b/giu],
  ['furthermore', /\bfurthermore\b/giu], ['moreover', /\bmoreover\b/giu], ['additionally', /\badditionally\b/giu],
  ['crucial', /\bcrucial\b/giu], ['pivotal', /\bpivotal\b/giu], ['elevate', /\belevat(?:e|es|ed|ing)\b/giu],
  ['empower', /\bempower(?:s|ed|ing)?\b/giu], ['foster', /\bfoster(?:s|ed|ing)?\b/giu], ['streamline', /\bstreamlin(?:e|es|ed|ing)\b/giu],
  ['landscape', /\blandscape\b/giu], ['journey', /\bjourney\b/giu], ['comprehensive', /\bcomprehensive\b/giu],
  ['unparalleled', /\bunparalleled\b/giu], ['top-notch', /\btop[- ]notch\b/giu], ['hassle-free', /\bhassle[- ]free\b/giu],
  ['world-class', /\bworld[- ]class\b/giu], ['peace of mind', /\bpeace of mind\b/giu], ['dive into', /\bdiv(?:e|ing) into\b/giu],
  ['ultimately', /\bultimately\b/giu], ["it's not just … / more than just", /\bit['’]s not just\b|\bnot just about\b|\bmore than just\b/giu],
  ['in essence', /\bin essence\b/giu], ['when it comes to', /\bwhen it comes to\b/giu], ['boasts', /\bboasts?\b/giu],
];

const RECAP_HEADING = /^(?:conclusion|in conclusion|final thoughts|wrapping (?:it )?up|summary|in summary|key takeaways|the bottom line|closing thoughts)\b/iu;

export function homepageWordRange(brief = {}) {
  const raw = brief.homepage_word_target;
  if (raw === undefined || raw === null || raw === '') return {min: 2000, max: 5000, target: null};
  const target = Number(raw);
  if (!Number.isInteger(target) || target < 2000 || target > 5000) throw new Error('homepage_word_target must be a whole number from 2000 to 5000');
  return {min: Math.max(2000, target - 500), max: Math.min(5000, target + 500), target};
}

const sentencesOf = text => String(text).replace(/\s+/g, ' ').split(/(?<=[.!?…])\s+(?=["'“‘(]?[\p{Lu}\p{N}])/u)
  .map(s => s.trim()).filter(s => countWords(s) >= 3);
const snippet = (text, index) => {
  const start = Math.max(0, text.lastIndexOf('.', index) + 1, index - 110);
  const endDot = text.indexOf('.', index);
  const end = Math.min(text.length, endDot < 0 ? index + 140 : Math.min(endDot + 1, index + 160));
  return text.slice(start, end).trim();
};

// Check one article. `html` may be a full page or a fragment; `text` is used when there is no HTML.
export function voiceCheck({html = null, text = null} = {}) {
  const main = html !== null ? pageRegions(html).main : null;
  const plain = main !== null ? htmlText(main) : String(text || '').replace(/^#+\s*/gmu, '').replace(/[*_`>]/g, '');
  const words = countWords(plain);
  const issues = [];
  const add = (severity, code, message, examples = []) => issues.push({severity, code, message, examples: examples.slice(0, 3)});

  for (const [label, pattern] of BANNED) {
    const hits = [...plain.matchAll(pattern)];
    if (hits.length) add('error', 'stock_phrase', `"${label}" reads as machine-written (${hits.length}×). Rewrite in plain words.`, hits.map(h => snippet(plain, h.index)));
  }
  const filler = OVERUSED.map(([label, pattern]) => [label, [...plain.matchAll(pattern)]]).filter(([, hits]) => hits.length);
  const fillerTotal = filler.reduce((sum, [, hits]) => sum + hits.length, 0);
  const fillerBudget = Math.max(3, Math.floor(words / 700));
  if (fillerTotal > fillerBudget)
    add('error', 'filler_words', `${fillerTotal} marketing filler words (limit ${fillerBudget} for ${words} words): ${filler.map(([l, h]) => `${l} ${h.length}×`).join(', ')}. Replace them with concrete details.`,
      filler.flatMap(([, hits]) => hits.map(h => snippet(plain, h.index))));
  for (const [label, hits] of filler) if (hits.length >= 4)
    add('error', 'repeated_word', `"${label}" is used ${hits.length} times. Use it at most 3 times.`, hits.map(h => snippet(plain, h.index)));

  const dashes = (plain.match(/—|\s–\s|\s--\s/g) || []).length;
  const dashBudget = Math.max(3, Math.floor(words / 250));
  if (dashes > dashBudget) add('error', 'em_dashes', `${dashes} em dashes (limit ${dashBudget}). Use periods, commas or parentheses for most of them.`);

  // Sentence rhythm, measured on paragraph prose (not headings, lists or buttons).
  const prose = main !== null ? [...main.matchAll(/<p\b[^>]*>([^]*?)<\/p\s*>/giu)].map(m => htmlText(m[1])).join(' ') || plain : plain;
  const sentences = sentencesOf(prose);
  const lengths = sentences.map(countWords);
  let rhythm = null;
  if (lengths.length >= 25) {
    const mean = lengths.reduce((a, b) => a + b, 0) / lengths.length;
    const sd = Math.sqrt(lengths.reduce((a, b) => a + (b - mean) ** 2, 0) / lengths.length);
    rhythm = Math.round(sd / mean * 100) / 100;
    if (rhythm < 0.34) add('error', 'monotone_sentences', `Sentences are all about the same length (average ${Math.round(mean)} words, variation ${rhythm}). Mix short punchy sentences with longer ones.`);
    const short = lengths.filter(n => n <= 8).length / lengths.length;
    if (short < 0.08) add('warn', 'no_short_sentences', 'Almost no short sentences. Real people break up explanations with a few short lines.');
  }
  if (sentences.length >= 20) {
    const openings = new Map();
    for (const s of sentences) {
      const key = s.toLowerCase().replace(/[^\p{L}\p{N}'’ ]/gu, '').split(/\s+/).slice(0, 2).join(' ');
      if (key) openings.set(key, [...(openings.get(key) || []), s]);
    }
    for (const [opening, list] of openings)
      if (list.length >= 5 && list.length / sentences.length > 0.05)
        add('error', 'repeated_openings', `${list.length} sentences start with "${opening}". Vary how sentences begin.`, list.map(s => s.slice(0, 160)));
  }
  const triads = (prose.match(/\b[\p{L}-]+, [\p{L}-]+(?: [\p{L}-]+)?,? and [\p{L}-]+\b/gu) || []).length;
  if (words >= 400 && triads > Math.max(4, Math.floor(words / 300)))
    add('warn', 'list_of_three', `${triads} "X, Y and Z" lists. Groups of three on repeat sound formulaic.`);

  if (main !== null) {
    const headings = [...main.matchAll(/<h2\b[^>]*>([^]*?)<\/h2\s*>/giu)].map(m => htmlText(m[1]));
    const recap = headings.filter(h => RECAP_HEADING.test(h));
    if (recap.length) add('error', 'recap_ending', `Recap heading "${recap[0]}". End with something useful (a next step, a tip, the CTA) instead of summarising.`);
    const sections = main.split(/<h2\b/iu).slice(1).map(part => (part.match(/<p\b/giu) || []).length);
    if (sections.length >= 5) {
      const counts = new Map(); for (const n of sections) counts.set(n, (counts.get(n) || 0) + 1);
      if (Math.max(...counts.values()) / sections.length >= 0.8)
        add('warn', 'uniform_sections', `${sections.length} sections with the same number of paragraphs. Let sections differ in length and shape (lists, examples, short answers).`);
      const formula = headings.filter(h => /:\s/.test(h) || /\?$/.test(h)).length;
      if (headings.length >= 5 && formula / headings.length > 0.7)
        add('warn', 'formula_headings', 'Most headings follow one pattern ("X: Y" or questions). Mix heading styles.');
    }
  }
  return {words, sentences: sentences.length, rhythm, issues, passed: !issues.some(i => i.severity === 'error')};
}

// Which pages carry article copy: the homepage when it is built, and blog posts when the blog is on.
export function articlePages(pages, brief = {}, extraRoutes = []) {
  const blogPath = '/' + String(brief.blog_path || '/blog/').replace(/^\/+|\/+$/g, '') + '/';
  return pages.filter(page => extraRoutes.includes(page.route) ||
    (page.route === '/' && (brief.homepage_scope ?? 'build') === 'build') ||
    (brief.blog_enabled === true && page.route.startsWith(blogPath) && page.route !== blogPath &&
      !/\/(?:page|tag|tags|category|categories|author)\//u.test(page.route.slice(blogPath.length - 1))));
}

export function checkSite({dir, brief = {}, routes = [], baseline = null}) {
  const root = path.resolve(dir);
  if (!fs.existsSync(path.join(root, 'index.html'))) throw new Error(`No index.html in ${root}. Point --dir at the built site folder.`);
  const range = (brief.homepage_scope ?? 'build') === 'build' ? homepageWordRange(brief) : null;
  const pages = articlePages(scanSite(root), brief, routes).map(page => {
    const result = voiceCheck({html: page.html});
    // Older pages this task did not touch are reported for information only; they never block the task.
    if (page.route !== '/' && unchangedSinceBaseline(baseline, page.file, page.html))
      return {route: page.route, file: page.file, ...result, legacy: true, legacy_passed: result.passed, passed: true,
        issues: result.issues.map(i => ({...i, severity: 'info', message: 'Existing page not changed by this task: ' + i.message}))};
    if (page.route === '/' && range && (result.words < range.min || result.words > range.max)) {
      result.issues.unshift({severity: 'error', code: 'homepage_length', examples: [],
        message: `Homepage article has ${result.words} words; this website needs ${range.min}–${range.max} (target ${range.target ?? 'any'}). Add useful sections or trim padding.`});
      result.passed = false;
    }
    return {route: page.route, file: page.file, ...result};
  });
  return {tool: 'voice-check', version: 1, checked_at: new Date().toISOString(), dir: root, rules: VOICE_RULES,
    word_range: range, passed: pages.length > 0 && pages.every(p => p.passed), pages};
}

export function voiceMarkdown(report) {
  const lines = [`# Human voice check`, '', `Result: **${report.passed ? 'PASS' : 'REWRITE NEEDED'}** · ${report.checked_at}`, `Rules: ${report.rules}`, ''];
  if (report.word_range) lines.push(`Homepage length: ${report.word_range.min}–${report.word_range.max} words${report.word_range.target ? ` (target ${report.word_range.target})` : ''}`, '');
  for (const page of report.pages) {
    lines.push(`## ${page.route} — ${page.passed ? 'pass' : 'rewrite'} (${page.words} words, rhythm ${page.rhythm ?? 'n/a'})`, '');
    if (!page.issues.length) lines.push('No issues.', '');
    for (const issue of page.issues) {
      lines.push(`- **${issue.severity === 'error' ? 'Fix' : 'Consider'}:** ${issue.message}`);
      for (const example of issue.examples) lines.push(`  - "${example}"`);
    }
    lines.push('');
  }
  return lines.join('\n');
}

function siteRoot(project) {
  const p = path.resolve(project);
  if (fs.existsSync(path.join(p, 'package.json')) && fs.existsSync(path.join(p, 'public'))) {
    for (const out of ['dist', 'out', 'build']) if (fs.existsSync(path.join(p, out, 'index.html'))) return path.join(p, out);
  }
  for (const dir of [p, ...['dist', 'out', 'build', 'public'].map(d => path.join(p, d))]) if (fs.existsSync(path.join(dir, 'index.html'))) return dir;
  return p;
}

function main(argv) {
  const args = {}; const routes = [];
  for (let i = 0; i < argv.length; i++) {
    if (!argv[i].startsWith('--')) continue;
    const key = argv[i].slice(2), value = argv[i + 1] && !argv[i + 1].startsWith('--') ? argv[++i] : true;
    if (key === 'page') routes.push(value); else args[key] = value;
  }
  if (args.help || (!args.dir && !args.project && !args.file && !args.text)) {
    console.log(`Usage:
  node lib/voice-check.mjs --dir <built site> --job <job>       Check the homepage and blog posts; saves artifacts/voice-check.json/.md
  node lib/voice-check.mjs --project <project folder> --job <job>
  node lib/voice-check.mjs --file <page.html>                    Check one built page
  node lib/voice-check.mjs --text <draft.md|txt>                  Check a draft before it is built
Options: --page /route/ (also check this route), --brief <brief.json>. Rules: ${VOICE_RULES}`);
    return 0;
  }
  const brief = args.brief ? JSON.parse(fs.readFileSync(args.brief, 'utf8')) : args.job && fs.existsSync(path.join(args.job, 'brief.json')) ? JSON.parse(fs.readFileSync(path.join(args.job, 'brief.json'), 'utf8')) : {};
  if (args.file || args.text) {
    const source = fs.readFileSync(args.file || args.text, 'utf8');
    const result = args.file ? voiceCheck({html: source}) : voiceCheck({text: source});
    console.log(JSON.stringify(result, null, 2));
    return result.passed ? 0 : 1;
  }
  const report = checkSite({dir: args.dir || siteRoot(args.project), brief, routes, baseline: args.job ? taskBaseline(args.job, brief) : null});
  if (args.job) {
    const out = path.join(args.job, 'artifacts'); fs.mkdirSync(out, {recursive: true});
    fs.writeFileSync(path.join(out, 'voice-check.json'), JSON.stringify(report, null, 2));
    fs.writeFileSync(path.join(out, 'voice-check.md'), voiceMarkdown(report));
  }
  console.log(JSON.stringify({passed: report.passed, word_range: report.word_range,
    pages: report.pages.map(p => ({route: p.route, words: p.words, passed: p.passed, fix: p.issues.filter(i => i.severity === 'error').map(i => i.message)}))}, null, 2));
  return report.passed ? 0 : 1;
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try { process.exitCode = main(process.argv.slice(2)); }
  catch (error) { console.error(error.message); process.exitCode = 2; }
}
