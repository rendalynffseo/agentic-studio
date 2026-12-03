import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {validatePackages, sitesNeedingInstall, installForJob, MISSING_DEPENDENCY} from './lib/site-install.mjs';

const job = () => { const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'site-install-')); fs.mkdirSync(path.join(dir, 'artifacts')); return dir; };

test('only plain npm package names can be installed', () => {
  assert.deepEqual(validatePackages(['vite', 'vite@5.4.0', '@astrojs/sitemap@^3', 'sharp@latest']), ['vite', 'vite@5.4.0', '@astrojs/sitemap@^3', 'sharp@latest']);
  for (const bad of ['git+https://github.com/x/y.git', 'https://evil.example/x.tgz', '../outside', 'file:../x', 'a b; rm -rf /', 'github:user/repo'])
    assert.throws(() => validatePackages([bad]), /plain npm package/, bad);
  assert.throws(() => validatePackages(Array(16).fill('x')), /1 to 15/);
});

test('missing-package failures are recognised', () => {
  for (const text of ["Error [ERR_MODULE_NOT_FOUND]: Cannot find package 'vite'", "'astro' is not recognized as an internal or external command", 'needs install: tailwindcss'])
    assert.ok(MISSING_DEPENDENCY.test(text), text);
  assert.ok(!MISSING_DEPENDENCY.test('The brief has no domain; ask the owner.'));
});

test('sites with uninstalled packages are found, and requests install only inside the task', () => {
  const dir = job();
  try {
    fs.mkdirSync(path.join(dir, 'site'));
    fs.writeFileSync(path.join(dir, 'site', 'package.json'), JSON.stringify({dependencies: {vite: '^5'}}));
    assert.deepEqual(sitesNeedingInstall(dir), [path.join(dir, 'site')]);
    fs.mkdirSync(path.join(dir, 'site', 'node_modules', 'vite'), {recursive: true});
    fs.writeFileSync(path.join(dir, 'site', 'node_modules', 'vite', 'package.json'), '{}');
    assert.deepEqual(sitesNeedingInstall(dir), []);

    const calls = [];
    fs.writeFileSync(path.join(dir, 'artifacts', 'install-request.json'), JSON.stringify({directory: 'site', packages: ['tailwindcss@3'], reason: 'styles'}));
    const done = installForJob(dir, {run: (folder, packages) => { calls.push([folder, packages]); return {ok: true, output: ''}; }});
    assert.deepEqual(calls, [[path.join(dir, 'site'), ['tailwindcss@3']]]);
    assert.equal(done[0].ok, true);
    assert.ok(!fs.existsSync(path.join(dir, 'artifacts', 'install-request.json')), 'request is consumed');
    assert.ok(fs.existsSync(path.join(dir, 'artifacts', 'install-result.json')));

    fs.writeFileSync(path.join(dir, 'artifacts', 'install-request.json'), JSON.stringify({directory: '../../escape', packages: ['x']}));
    const refused = installForJob(dir, {run: () => assert.fail('must not install outside the task')});
    assert.equal(refused[0].ok, false);
    assert.match(refused[0].output, /inside the task/);
  } finally { fs.rmSync(dir, {recursive: true, force: true}); }
});
