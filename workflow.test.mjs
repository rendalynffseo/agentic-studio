import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import crypto from 'node:crypto';
import {validate} from './workflow.mjs';

const root = path.dirname(fileURLToPath(import.meta.url));
test('focused blog plans and built articles must use the requested keyword', () => {
  const job = fs.mkdtempSync(path.join(os.tmpdir(), 'blog-focus-'));
  const write = (file, value) => fs.writeFileSync(path.join(job, file), typeof value === 'string' ? value : JSON.stringify(value));
  fs.mkdirSync(path.join(job, 'artifacts'));
  write('brief.json', {workflow_team: 'specialist', blog_enabled: true, blog_keyword: 'Bonanza', blog_post_count: 1});
  const task = {id: '13', agent: 'blog-planning-agent', artifact: 'artifacts/handoff.json'};
  function handoff() {
    write(task.artifact, {stage_id: task.id, agent: task.agent, summary: 'Blog', handoff: 'Review',
      decisions: [], assumptions: [], sources: [], limitations: [], outputs: ['artifacts/blog-plan.json'],
      checks: [{name: 'Topic', passed: true, evidence: 'artifacts/blog-plan.json'}]});
  }
  const post = {title: 'Bonanza withdrawals', primary_query: 'Bonanza payout steps', output_file: 'post.html'};
  handoff();
  write('artifacts/blog-plan.json', {posts: [{...post, title: 'Generic withdrawals'}]});
  assert.throws(() => validate(job, task), /must use "Bonanza"/);
  write('artifacts/blog-plan.json', {posts: [post]});
  assert.doesNotThrow(() => validate(job, task));
  Object.assign(task, {id: '09', agent: 'qa-agent'});
  handoff();
  write('post.html', '<main><h1>Bonanza withdrawals</h1><p>Generic advice</p></main>');
  assert.throws(() => validate(job, task), /article copy/);
  write('post.html', '<main><h1>Bonanza withdrawals</h1><p>Check the terms on Bonanza.</p></main>');
  assert.doesNotThrow(() => validate(job, task));
});
test('sequential handoffs, evidence gates, retry, reopen, and full completion', () => {
  const job = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'seo-workflow-')), 'job');
  function cli(command, options = [], ok = true) {
    const result = spawnSync(process.execPath, [path.join(root, 'workflow.mjs'), command, '--job', job, ...options], {encoding: 'utf8'});
    assert.equal(result.status, ok ? 0 : 1, result.stderr);
    return result.stdout;
  }
  const state = () => JSON.parse(fs.readFileSync(path.join(job, 'state.json'), 'utf8'));
  const classicBrief=path.join(path.dirname(job),'classic-brief.json');
  fs.writeFileSync(classicBrief,JSON.stringify({...JSON.parse(fs.readFileSync(path.join(root,'templates/brief.json'),'utf8')),workflow_team:'classic',homepage_word_target:undefined,writing_voice:undefined}));
  cli('init', ['--brief', classicBrief]);
  cli('init', ['--brief', path.join(root, 'templates/brief.json')], false);
  cli('claim', ['--agent', 'planning-agent'], false);
  cli('complete', ['--agent', 'queue-agent'], false);
  cli('claim', ['--agent', 'queue-agent']);
  cli('claim', ['--agent', 'queue-agent'], false);
  cli('complete', ['--agent', 'queue-agent'], false);
  cli('fail', ['--agent', 'queue-agent', '--reason', 'Need brief']);
  cli('claim', ['--agent', 'queue-agent'], false);
  cli('retry');
  for (const task of state().tasks) {
    cli('claim', ['--agent', task.agent]);
    const report = `artifacts/${task.id}-report.md`;
    fs.writeFileSync(path.join(job, report), 'Saved work and validation evidence');
    const artifact = {...JSON.parse(fs.readFileSync(path.join(root, 'templates/deliverable.json'), 'utf8')), stage_id: task.id, agent: task.agent, outputs: [report], checks: [{name: 'Role acceptance', passed: true, evidence: report}]};
    if (task.id === '07') {
      fs.writeFileSync(path.join(job, task.artifact), JSON.stringify(artifact));
      cli('complete', ['--agent', task.agent], false);
      const library = JSON.parse(fs.readFileSync(path.join(root, 'vendor/templates/library-manifest.json'), 'utf8'));
      const source = fs.readFileSync(path.join(root, library.templates.find(template => template.id === 't2').stylesheet_path));
      fs.writeFileSync(path.join(job, 'artifacts/template-source.txt'), source);
      artifact.design = {catalog_url: 'https://igaming-templates.vercel.app', template_id: 't2', download_url: 'https://igaming-templates.vercel.app/downloads/iGaming_Templates_2_AppGuide.zip', source_evidence: 'artifacts/template-source.txt', stylesheet_sha256: crypto.createHash('sha256').update(source).digest('hex'), adaptation_evidence: report, library_version: library.version, selection_evidence: 'artifacts/template-selection.json'};
      fs.writeFileSync(path.join(job, task.artifact), JSON.stringify({...artifact, design: {...artifact.design, stylesheet_sha256: 'wrong'}}));
      cli('complete', ['--agent', task.agent], false);
      fs.writeFileSync(path.join(job, task.artifact), JSON.stringify({...artifact, design: {...artifact.design, template_id: 'missing'}}));
      cli('complete', ['--agent', task.agent], false);
      const fabricated = '/* An unrelated stylesheet with a matching self-declared hash. */';
      fs.writeFileSync(path.join(job, 'artifacts/template-source.txt'), fabricated);
      fs.writeFileSync(path.join(job, task.artifact), JSON.stringify({...artifact, design: {...artifact.design, stylesheet_sha256: crypto.createHash('sha256').update(fabricated).digest('hex')}}));
      cli('complete', ['--agent', task.agent], false);
      fs.writeFileSync(path.join(job, 'artifacts/template-source.txt'), source);
    }
    if (task.agent === 'qa-agent') {
      fs.writeFileSync(path.join(job, task.artifact), JSON.stringify(artifact));
      cli('complete', ['--agent', task.agent], false);
      const homepageReport = 'artifacts/homepage-qa.json';
      artifact.outputs.push(homepageReport);
      fs.writeFileSync(path.join(job, task.artifact), JSON.stringify(artifact));
      const homepage = {
        word_count: 2600,
        image: {source: '/featured.webp', alt: 'View of the fixture shop', evidence: report},
        cta: {label: 'Contact the shop', destination: '/contact/', event: 'homepage_primary_cta_click', evidence: report},
        flow: {desktop_evidence: report, mobile_evidence: report},
      };
      const saveHomepage = value => fs.writeFileSync(path.join(job, homepageReport), JSON.stringify(value));
      saveHomepage({...homepage, word_count: 5001});
      cli('complete', ['--agent', task.agent], false);
      saveHomepage({...homepage, word_count: 1999});
      cli('complete', ['--agent', task.agent], false);
      saveHomepage({...homepage, cta: {...homepage.cta, destination: ''}});
      cli('complete', ['--agent', task.agent], false);
      saveHomepage(homepage);
    }
    fs.writeFileSync(path.join(job, task.artifact), JSON.stringify({...artifact, checks: [{name: 'Failed check', passed: false, evidence: report}]}));
    cli('complete', ['--agent', task.agent], false);
    fs.writeFileSync(path.join(job, task.artifact), JSON.stringify({...artifact, outputs: ['../outside.md']}));
    cli('complete', ['--agent', task.agent], false);
    fs.writeFileSync(path.join(job, task.artifact), JSON.stringify(artifact));
    cli('complete', ['--agent', task.agent]);
  }
  assert.equal(JSON.parse(cli('next')).status, 'complete');
  cli('reopen', ['--stage', '06', '--reason', 'Content correction']);
  assert.ok(state().tasks.slice(0, 5).every(t => t.status === 'done'));
  assert.ok(state().tasks.slice(5).every(t => t.status === 'pending'));
  assert.equal(JSON.parse(cli('next')).agent, 'content-agent');
});
