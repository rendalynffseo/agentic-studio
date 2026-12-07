// Step queue for the orchestrator (sequential, except steps in a parallel group). Node.js 18+, no dependencies.
import fs from 'node:fs';
import path from 'node:path';
import {realpath} from './lib/safe-path.mjs';
import {fileURLToPath} from 'node:url';
import crypto from 'node:crypto';
import {recommendTemplate,applySelectionToBrief,loadTemplateLibrary} from './lib/template-selection.mjs';
import {normalizeUserContent,activeUserContent,prepareUserContent,validatePlacementMap,verifyUserContent,saveUserContent} from './lib/user-content.mjs';

import {teamTasks,agentPrompt,availableTasks,PARALLEL_GROUPS} from './lib/agent-team.mjs';
export {availableTasks,PARALLEL_GROUPS};
import {homepageWordRange,checkSite,taskBaseline} from './lib/voice-check.mjs';
const now = () => new Date().toISOString();
const read = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
function save(file, value) {
  fs.writeFileSync(file + '.tmp', JSON.stringify(value, null, 2) + '\n');
  fs.renameSync(file + '.tmp', file);
}
function requireThat(condition, message) { if (!condition) throw new Error(message); }
// Parallel agents update state.json from separate processes, so every change is made under a lock file.
function lockState(job) {
  const file = path.join(job, 'state.lock'), deadline = Date.now() + 120000, me = JSON.stringify({pid: process.pid, at: now()});
  for (;;) {
    try { fs.writeFileSync(file, me, {flag: 'wx'}); return () => { try { if (fs.readFileSync(file, 'utf8') === me) fs.unlinkSync(file); } catch {} }; }
    catch (error) {
      if (error.code !== 'EEXIST') throw error;
      let stale = false;
      try { const owner = JSON.parse(fs.readFileSync(file, 'utf8')); stale = !pidAlive(owner.pid) || Date.now() - Date.parse(owner.at) > 600000; } catch { stale = true; }
      if (stale) { try { fs.unlinkSync(file); } catch {} continue; }
      requireThat(Date.now() < deadline, 'Another agent is updating this task; try again in a moment.');
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 50);
    }
  }
}
function pidAlive(pid) { if (!Number.isInteger(pid)) return false; try { process.kill(pid, 0); return true; } catch (error) { return error.code === 'EPERM'; } }
function evidence(job, value) {
  requireThat(typeof value === 'string' && value.trim(), 'Evidence needs a file path');
  const file = realpath(path.resolve(job, value));
  const relative = path.relative(realpath(job), file);
  requireThat(relative && relative !== '..' && !relative.startsWith('..' + path.sep) && !path.isAbsolute(relative), 'Evidence must stay inside the job directory');
  const stat = fs.statSync(file);
  requireThat(stat.isFile() && stat.size > 0, `Missing or empty evidence: ${value}`);
  return file;
}
// Human-voice gate (briefs with writing_voice "human"): QA must save a passing voice-check report,
// and the workflow re-runs the check on the built site so the report cannot be hand-written.
function validateVoice(job, brief, task, data) {
  if (task.agent !== 'qa-agent' || brief.writing_voice !== 'human' ||
      !((brief.homepage_scope ?? 'build') === 'build' || brief.blog_enabled === true)) return;
  const reportPath = 'artifacts/voice-check.json';
  requireThat(data.outputs.includes(reportPath), `Include the human voice check: run node lib/voice-check.mjs --dir <built site> --job <job> and list ${reportPath}`);
  const report = read(evidence(job, reportPath));
  requireThat(report?.tool === 'voice-check' && typeof report.dir === 'string' && report.dir, 'voice-check.json must come from lib/voice-check.mjs');
  requireThat(fs.existsSync(report.dir), `The checked site folder no longer exists: ${report.dir}`);
  const fresh = checkSite({dir: report.dir, brief, baseline: taskBaseline(job, brief)});
  const failing = fresh.pages.filter(p => !p.passed);
  requireThat(fresh.pages.length > 0, 'The voice check found no homepage or blog posts in the checked folder');
  if (failing.length) throw new Error(`Human voice check failed on ${failing.map(p => p.route).join(', ')}: ${failing[0].issues.filter(i => i.severity === 'error').map(i => i.message).slice(0, 3).join(' ')} See artifacts/voice-check.md.`);
  if ((brief.homepage_scope ?? 'build') === 'build') requireThat(fresh.pages.some(p => p.route === '/'), 'The voice check must include the homepage');
}
function validateBlogKeyword(job, brief, task) {
  const keyword = typeof brief.blog_keyword === 'string' ? brief.blog_keyword.trim() : '';
  if (brief.blog_enabled !== true || !keyword ||
      !['blog-planning-agent', 'qa-agent'].includes(task.agent) ||
      (task.agent === 'qa-agent' && brief.workflow_team !== 'specialist')) return;
  const parts = keyword.split(/\s+/u).map(part => part.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
  const match = new RegExp(`(?<![\\p{L}\\p{N}])${parts.join('\\s+')}(?![\\p{L}\\p{N}])`, 'iu');
  const plan = read(evidence(job, 'artifacts/blog-plan.json'));
  requireThat(Array.isArray(plan.posts) && plan.posts.length === Number(brief.blog_post_count),
    'The blog plan must contain the requested number of posts');
  const files = new Set();
  for (const [index, post] of plan.posts.entries()) {
    requireThat(post && typeof post.title === 'string' && match.test(post.title) &&
      typeof post.primary_query === 'string' && match.test(post.primary_query),
    `Blog post ${index + 1} must use "${keyword}" in the title and primary search query`);
    if (task.agent !== 'qa-agent') continue;
    const page = evidence(job, post.output_file);
    requireThat(/\.html?$/i.test(page) && !files.has(page), 'Each planned blog post needs its own built HTML file');
    files.add(page);
    const html = fs.readFileSync(page, 'utf8').replace(/<!--[^]*?-->|<(script|style|template)\b[^>]*>[^]*?<\/\1\s*>/gi, '');
    const heading = html.match(/<h1\b[^>]*>([^]*?)<\/h1\s*>/i)?.[1] ?? '';
    const normalize = value => value.replace(/<[^>]*>/g, '').replace(/&nbsp;|&#160;|&#xA0;/gi, ' ').replace(/&amp;/gi, '&');
    const main = html.match(/<(main|article)\b[^>]*>([^]*?)<\/\1\s*>/i)?.[2] ?? '';
    const paragraphs = [...main.matchAll(/<p\b[^>]*>([^]*?)<\/p\s*>/gi)];
    requireThat(match.test(normalize(heading)) && paragraphs.some(paragraph => match.test(normalize(paragraph[1]))),
      `Built blog post ${index + 1} must use "${keyword}" in its main heading and article copy`);
  }
}
function validateIndexing(job, task, data) {
  const required = task.required_outputs || [];
  if (required.includes('artifacts/seo-audit.json')) {
    const audit = read(evidence(job, 'artifacts/seo-audit.json'));
    requireThat(audit.tool === 'seo-agent' && typeof audit.generated_at === 'string', 'Run node lib/seo-agent.mjs audit to produce artifacts/seo-audit.json');
    requireThat(audit.passed === true, `SEO audit has ${audit.errors?.length ?? 'unknown'} blocking errors; fix them and re-run the audit`);
    requireThat(audit.mode === 'production' || (typeof data.indexing_blocker === 'string' && data.indexing_blocker.trim()),
      'A preview-mode SEO audit requires an indexing_blocker explaining what prevents a production release');
  }
  if (required.includes('artifacts/indexing-report.json')) {
    const report = read(evidence(job, 'artifacts/indexing-report.json'));
    requireThat(['submitted', 'ready_pending_deployment', 'blocked'].includes(report.status), 'Indexing report status must be submitted, ready_pending_deployment or blocked');
    requireThat(typeof report.notes === 'string' && report.notes.trim(), 'Indexing report needs notes explaining its status');
    if (report.status !== 'ready_pending_deployment') {
      const live = read(evidence(job, report.live_check_evidence));
      requireThat(live.tool === 'seo-agent' && Array.isArray(live.results), 'Indexing report needs a seo-agent live-check evidence file');
    }
    if (report.status === 'submitted') {
      const submission = read(evidence(job, report.submission_evidence));
      requireThat(submission.tool === 'seo-agent' && submission.dry_run === false && submission.submissions?.some(s => s.submitted === true),
        'A submitted status requires a non-dry-run seo-agent submission accepted by at least one engine');
    }
  }
}
export function validate(job, task) {
  const file = evidence(job, task.artifact);
  const data = read(file);
  requireThat(data && typeof data === 'object' && !Array.isArray(data), 'Deliverable must be an object');
  requireThat(data.stage_id === task.id && data.agent === task.agent, 'Deliverable stage_id/agent mismatch');
  for (const key of ['summary', 'handoff']) requireThat(typeof data[key] === 'string' && data[key].trim(), `Missing ${key}`);
  for (const key of ['decisions', 'assumptions', 'sources', 'outputs', 'checks', 'limitations']) requireThat(Array.isArray(data[key]), `Missing ${key} list`);
  requireThat(data.outputs.length && data.checks.length, 'Substantive outputs and checks are required');
  for (const output of data.outputs) requireThat(evidence(job, output) !== file, 'Deliverable cannot be its own substantive output');
  for (const check of data.checks) {
    requireThat(check && typeof check.name === 'string' && check.name.trim(), 'Check needs a name');
    requireThat(check.passed === true, `Check has not passed: ${check.name}`);
    requireThat(evidence(job, check.evidence) !== file, 'Checks need substantive saved evidence');
  }
  for(const required of task.required_outputs||[]){requireThat(data.outputs.includes(required),`Include required role output: ${required}`);evidence(job,required);}
  const brief = read(path.join(job, 'brief.json'));
  validateBlogKeyword(job, brief, task);
  validateIndexing(job, task, data);
  if (task.agent === 'qa-agent' && brief.homepage_scope === 'build') {
    const reportPath = 'artifacts/homepage-qa.json';
    requireThat(data.outputs.includes(reportPath), `Include homepage QA output: ${reportPath}`);
    const reportFile = evidence(job, reportPath);
    const report = read(reportFile);
    const range = homepageWordRange(brief);
    requireThat(Number.isInteger(report?.word_count) && report.word_count >= range.min && report.word_count <= range.max,
      `Homepage must contain between ${range.min} and ${range.max} words of main content`);
    for (const [section, fields] of Object.entries({
      image: ['source', 'alt', 'evidence'],
      cta: ['label', 'destination', 'event', 'evidence'],
      flow: ['desktop_evidence', 'mobile_evidence'],
    })) {
      for (const field of fields) {
        const value = report[section]?.[field];
        requireThat(typeof value === 'string' && value.trim(), `Homepage QA needs ${section}.${field}`);
        if (field.endsWith('evidence')) {
          const checkFile = evidence(job, value);
          requireThat(checkFile !== reportFile && checkFile !== file, 'Homepage checks need separate saved evidence');
        }
      }
    }
  }
  validateVoice(job, brief, task, data);
  if (['06','07','09'].includes(task.id) && activeUserContent(brief).length) {
    requireThat(data.user_content, 'Supplied content needs source and placement evidence');
    const snapshot = read(evidence(job, data.user_content.source_evidence));
    const placement = read(evidence(job, data.user_content.placement_evidence));
    validatePlacementMap(brief, snapshot, placement);
    if (task.id !== '06') {
      requireThat(typeof brief.project_path === 'string' && brief.project_path.trim(), 'Set project_path before verifying supplied copy in the built site');
      const project = realpath(path.resolve(fileURLToPath(new URL('.', import.meta.url)), brief.project_path));
      requireThat(typeof data.user_content.output_directory === 'string', 'Record the built output directory relative to the project');
      const output = realpath(path.resolve(project, data.user_content.output_directory));
      const relative = path.relative(project, output);
      requireThat(relative !== '..' && !relative.startsWith('..'+path.sep) && !path.isAbsolute(relative), 'Content output must stay inside the website project');
      const verified = verifyUserContent(brief, snapshot, placement, output);
      requireThat(verified.passed, 'Built pages do not contain every supplied block exactly: '+verified.blocks.filter(b=>!b.passed).map(b=>b.block_id).join(', '));
      const report = read(evidence(job, data.user_content.verification_evidence));
      requireThat(report.passed === true && report.source_sha256 === verified.source_sha256 && report.output_directory === output, 'Save the current exact-content verification report');
    }
  }
  if (task.id === '07' && brief.design_catalog_url) {
    const catalog = read(fileURLToPath(new URL('./config/template-catalog.json', import.meta.url)));
    const design = data.design;
    requireThat(design && design.catalog_url === brief.design_catalog_url && design.catalog_url === catalog.catalog_url, 'Design must identify the required template catalog');
    const selected = catalog.templates.find(template => template.id === design.template_id);
    requireThat(selected, 'Design must select a template from the catalog');
    requireThat(!brief.design_template_id || brief.design_template_id === 'auto' || brief.design_template_id === selected.id, 'Design template does not match the brief');
    requireThat(design.download_url === catalog.catalog_url + '/downloads/' + selected.download, 'Design must record the selected source download URL');
    const source = evidence(job, design.source_evidence);
    const hash = crypto.createHash('sha256').update(fs.readFileSync(source)).digest('hex');
    requireThat(design.stylesheet_sha256 === hash, 'Template source stylesheet checksum does not match saved evidence');
    evidence(job, design.adaptation_evidence);
    if (brief.design_selection_required) {
      const {library} = loadTemplateLibrary();
      const installed = library.templates.find(template => template.id === selected.id);
      requireThat(brief.design_selected_template_id === selected.id, 'Design does not match the task’s selected template');
      requireThat(design.stylesheet_sha256 === installed.stylesheet_sha256, 'Source evidence is not the installed template stylesheet');
      requireThat(brief.design_library_version === library.version && design.library_version === library.version, 'Template library selection is stale; review it again');
      const choice = read(evidence(job, design.selection_evidence));
      requireThat(choice.template_id === selected.id && choice.library_version === library.version && typeof choice.reason === 'string' && choice.reason.trim(), 'Template selection evidence is missing or inconsistent');
    }
  }
}

export function run(argv) {
  const [command, ...rest] = argv;
  const allowed = {init: ['brief'], status: [], next: [], claim: ['agent'], complete: ['agent'], fail: ['agent', 'reason'], retry: [], reopen: ['stage', 'reason'], 'set-content':['input'], 'agent-prompt':['agent'], 'upgrade-team':[]};
  if (!command || command === '--help') {
    console.log('node workflow.mjs <init|status|next|claim|complete|fail|retry|reopen|set-content|agent-prompt|upgrade-team> --job <directory>\ninit: --brief <json>\nclaim/complete/fail: --agent <name>\nfail/reopen: --reason <text>\nreopen: --stage <task ID from state.json>\nset-content: --input <content JSON>');
    return;
  }
  requireThat(Object.hasOwn(allowed, command), 'Unknown command');
  const args = {};
  for (let i = 0; i < rest.length; i += 2) {
    requireThat(rest[i].startsWith('--') && rest[i + 1] && !rest[i + 1].startsWith('--'), 'Options require values');
    const key = rest[i].slice(2);
    requireThat(['job', ...allowed[command], ...(command === 'retry' ? ['agent'] : [])].includes(key) && !Object.hasOwn(args, key), `Unknown or repeated option: ${key}`);
    args[key] = rest[i + 1];
  }
  for (const key of ['job', ...allowed[command]]) requireThat(args[key]?.trim(), `Missing --${key}`);
  const job = path.resolve(args.job);
  const stateFile = path.join(job, 'state.json');
  if (command === 'init') {
    const brief = read(args.brief);
    requireThat(!brief.workflow_team||['classic','specialist'].includes(brief.workflow_team),'workflow_team must be classic or specialist');
    requireThat(brief && typeof brief.project_name === 'string' && brief.project_name.trim() && typeof brief.request === 'string' && brief.request.trim(), 'Brief needs project_name and request');
    const homepageScope = brief.homepage_scope ?? 'build';
    requireThat(['build','preserve'].includes(homepageScope), 'homepage_scope must be build or preserve');
    homepageWordRange(brief);
    requireThat(brief.writing_voice === undefined || ['human','off'].includes(brief.writing_voice), 'writing_voice must be human or off');
    requireThat(!fs.existsSync(job) || fs.readdirSync(job).length === 0, 'Use a new or empty job directory');
    const selection = recommendTemplate(brief);
    const selectedBrief = {...applySelectionToBrief(brief, selection),...normalizeUserContent(brief),homepage_scope:homepageScope};
    fs.mkdirSync(path.join(job, 'artifacts'), {recursive: true});
    save(path.join(job, 'brief.json'), selectedBrief);
    save(path.join(job, 'artifacts/template-selection.json'), selection);
    prepareUserContent(job, selectedBrief);
    save(stateFile, {version: 1, project_name: brief.project_name, created_at: now(), workflow_team: brief.workflow_team||'classic', tasks: teamTasks(selectedBrief), design_selection: {template_id:selection.template_id,name:selection.template_name,mode:selection.mode,reason:selection.reason,artifact:'artifacts/template-selection.json'}, events: [{at:now(),action:'template_selected',stage:'02',reason:`${selection.template_id} — ${selection.template_name}: ${selection.reason}`} ]});
    console.log(`Created ${job}; read ORCHESTRATOR.md before executing tasks.`);
    return;
  }
  if (command === 'set-content') { console.log(JSON.stringify(saveUserContent(job, read(args.input)),null,2)); return; }
  const release = ['claim', 'complete', 'fail', 'retry', 'reopen', 'upgrade-team'].includes(command) ? lockState(job) : () => {};
  try {
  const state = read(stateFile);
  if(command==='agent-prompt'){console.log(agentPrompt(job,state,args.agent));return;}
  if(command==='upgrade-team'){
    requireThat(!state.tasks.some(t=>['running','done'].includes(t.status)), 'Upgrade only before execution starts; create a new task for work already in progress');
    const brief=read(path.join(job,'brief.json'));brief.workflow_team='specialist';
    const old=new Map(state.tasks.map(t=>[t.agent,t]));state.tasks=teamTasks(brief).map(t=>({...t,...(old.get(t.agent)||{}),title:t.title,station:t.station,responsibility:t.responsibility,instruction_file:t.instruction_file,required_outputs:t.required_outputs}));
    state.workflow_team='specialist';state.events.push({at:now(),action:'team_upgraded',stage:'01',reason:'Assigned one dedicated agent per workflow role'});
    save(path.join(job,'brief.json'),brief);save(stateFile,state);console.log(JSON.stringify({agents:state.tasks.length,workflow_team:'specialist'}));return;
  }
  let task = state.tasks.find(t => t.status !== 'done');
  if (command === 'status') {
    console.log(`Project: ${state.project_name}`);
    for (const item of state.tasks) console.log(`${item.id}  ${item.status.padEnd(7)}  ${item.agent}  attempts=${item.attempts}`);
    return;
  }
  if (command === 'next') { console.log(JSON.stringify(task ?? {status: 'complete'}, null, 2)); return; }
  if (command === 'reopen') {
    task = state.tasks.find(t => t.id === args.stage);
    requireThat(task, 'Unknown stage; use a task ID from state.json');
    for (const item of state.tasks.slice(state.tasks.indexOf(task))) {
      item.status = 'pending';
      for (const key of ['started_at', 'completed_at', 'failure']) delete item[key];
    }
  } else {
    requireThat(task, 'All tasks are complete; reopen a stage or create a new job');
    const open = availableTasks(state.tasks);
    if (['claim', 'complete', 'fail'].includes(command)) {
      const mine = open.find(t => t.agent === args.agent);
      requireThat(mine, `Next task belongs to ${open.map(t => t.agent).join(' or ')}`);
      task = mine;
    } else if (command === 'retry') {
      task = args.agent ? open.find(t => t.agent === args.agent) : (open.find(t => t.status === 'failed') || task);
      requireThat(task, `Next task belongs to ${open.map(t => t.agent).join(' or ')}`);
    }
    if (command === 'claim') {
      requireThat(task.status === 'pending', 'Only pending tasks can be claimed');
      Object.assign(task, {status: 'running', started_at: now(), attempts: task.attempts + 1});
    } else if (command === 'complete') {
      requireThat(task.status === 'running', 'Claim the task before completing it');
      validate(job, task);
      Object.assign(task, {status: 'done', completed_at: now()});
    } else if (command === 'fail') {
      requireThat(task.status === 'running', 'Only running tasks can fail');
      Object.assign(task, {status: 'failed', failure: args.reason});
    } else if (command === 'retry') {
      requireThat(task.status === 'failed', 'Only failed tasks can be retried');
      task.status = 'pending';
      delete task.failure;
    }
  }
  state.events.push({at: now(), action: command, stage: task.id, ...(args.reason ? {reason: args.reason} : {})});
  save(stateFile, state);
  console.log(JSON.stringify(task, null, 2));
  } finally { release(); }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try { run(process.argv.slice(2)); } catch (error) { console.error(`Error: ${error.message}`); process.exitCode = 1; }
}
