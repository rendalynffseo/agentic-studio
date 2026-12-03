// Installs what a website build needs, outside the AI sandbox (which has no internet).
// - npm packages listed in a site's package.json but not installed yet
// - packages the AI asks for in artifacts/install-request.json
// Safety: registry package names only (no URLs, git, file or path specs), at most 15 per request, installed
// only into a folder inside the task, with install scripts disabled.
import fs from 'node:fs';
import path from 'node:path';
import {spawnSync} from 'node:child_process';

export const PACKAGE_NAME = /^(@[a-z0-9][a-z0-9._-]*\/)?[a-z0-9][a-z0-9._-]*(@[a-z0-9^~<>=.*+|\- ]{1,40})?$/i;
export const MISSING_DEPENDENCY = /cannot find (module|package)|ERR_MODULE_NOT_FOUND|is not recognized as an internal or external command|command not found|is not installed|not installed|needs? (an? )?install|missing (package|dependency|dependencies|module)|npm (ERR|error)|install-request\.json/i;
const read = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^﻿/, ''));

function inside(job, dir) {
  const full = path.resolve(job, dir || '.');
  const rel = path.relative(path.resolve(job), full);
  if (rel.startsWith('..') || path.isAbsolute(rel)) throw new Error('The install folder must be inside the task folder.');
  return full;
}

export function validatePackages(packages) {
  if (!Array.isArray(packages) || packages.length > 15) throw new Error('Ask for 1 to 15 packages at a time.');
  for (const name of packages) {
    if (typeof name !== 'string' || !PACKAGE_NAME.test(name.trim()) || /[:\\/]{2}|\.\.|^\.|^file:|^git|^http/i.test(name.trim()))
      throw new Error('Not a plain npm package name: ' + String(name).slice(0, 80));
  }
  return packages.map(name => name.trim());
}

// Folders in the task whose package.json lists packages that are not installed yet.
export function sitesNeedingInstall(job) {
  const result = [];
  for (const sub of ['site', '.', 'site/app', 'app', 'web']) {
    const dir = path.resolve(job, sub), file = path.join(dir, 'package.json');
    if (!fs.existsSync(file) || result.includes(dir)) continue;
    let manifest; try { manifest = read(file); } catch { continue; }
    const names = Object.keys({...(manifest.dependencies || {}), ...(manifest.devDependencies || {})});
    if (names.some(name => !fs.existsSync(path.join(dir, 'node_modules', ...name.split('/'), 'package.json')))) result.push(dir);
  }
  return result;
}

export function npmCommand(execPath = process.execPath) {
  const cli = path.join(path.dirname(execPath), 'node_modules', 'npm', 'bin', 'npm-cli.js');
  return fs.existsSync(cli) ? {file: execPath, prefix: [cli], shell: false} : {file: process.platform === 'win32' ? 'npm.cmd' : 'npm', prefix: [], shell: process.platform === 'win32'};
}

export function runNpm(dir, packages = []) {
  const npm = npmCommand();
  const args = [...npm.prefix, 'install', ...packages, '--no-audit', '--no-fund', '--ignore-scripts', '--loglevel=error'];
  const result = spawnSync(npm.file, args, {cwd: dir, encoding: 'utf8', windowsHide: true, timeout: 15 * 60 * 1000, shell: npm.shell, maxBuffer: 20e6});
  const output = String(result.stderr || '') + String(result.stdout || '');
  return {ok: result.status === 0, output: (result.error ? result.error.message + ' ' : '') + output.trim().slice(-2000)};
}

// Handles the AI's install request and any site with uninstalled packages. Returns what was done.
export function installForJob(job, {run = runNpm} = {}) {
  const done = [];
  const requestFile = path.join(job, 'artifacts', 'install-request.json');
  if (fs.existsSync(requestFile)) {
    let entry;
    try {
      const request = read(requestFile);
      const dir = inside(job, request.directory || 'site');
      const packages = validatePackages(request.packages || []);
      fs.mkdirSync(dir, {recursive: true});
      if (!fs.existsSync(path.join(dir, 'package.json'))) fs.writeFileSync(path.join(dir, 'package.json'), JSON.stringify({name: 'site', private: true}, null, 2));
      entry = {directory: path.relative(job, dir) || '.', packages, reason: String(request.reason || '').slice(0, 300), ...run(dir, packages)};
    } catch (error) { entry = {ok: false, output: error.message, packages: []}; }
    done.push(entry);
    fs.rmSync(requestFile, {force: true});
  }
  for (const dir of sitesNeedingInstall(job)) {
    if (done.some(d => path.resolve(job, d.directory || '.') === dir && d.ok)) continue;
    done.push({directory: path.relative(job, dir) || '.', packages: ['(from package.json)'], ...run(dir, [])});
  }
  if (done.length) {
    const file = path.join(job, 'artifacts', 'install-result.json');
    fs.mkdirSync(path.dirname(file), {recursive: true});
    fs.writeFileSync(file, JSON.stringify({tool: 'site-install', at: new Date().toISOString(), installs: done}, null, 2));
  }
  return done;
}
