# Run agents without VS Code

1. Open Agentic Studio, create or select a task, and choose **Start or continue task**. **AI** in the left rail also opens worker settings.
2. The panel detects `codex.exe` and checks its signed-in account. VS Code does not have to be running, even if the detected executable was installed with its extension. You can choose a separate Codex CLI executable with **Choose engine**. Node.js must be installed on PATH.
3. If needed, choose **Sign in** and follow the one-time device sign-in instructions shown in the panel. Account credentials stay with the Codex CLI; the app does not ask for or store an API key. Device sign-in output is not saved to task logs.
4. Click **Start or continue**. A new hidden Codex process performs the next role and saves its deliverable. The desktop independently checks the evidence before starting the next separate process. Progress and robot activity follow the real queue.

**Pause after this step** lets the active role finish and then stops handoffs. **Stop now** terminates the active process tree, preserves partial files, and marks interrupted work for review. Review failures, use **Retry current task** in the main panel, and Start again. Ordinary internet/account usage limits and normal execution permissions still apply; the worker does not bypass sandboxing or approvals. Missing access is reported as a blocker rather than a fake completion.

Closing the worker panel while work is active hides it; the main app keeps running. Open it again with AI. Pause or stop before closing the main app. A workspace lock prevents another window from launching duplicate workers. A reopened panel can read the active job log and send pause/stop controls to its existing desktop worker. If a stage was interrupted and no worker remains, **Recover a stuck step** marks it failed for review after your confirmation; it does not delete files or automatically retry it.

Task data, logs and worker status stay in `jobs/<id>/`. Engine path settings are local in `desktop/worker-settings.json`. These files are excluded from GitHub. The runner never treats an engine's successful exit or text claiming success as evidence that the job completed. Failed, missing or invalid deliverables stop the handoff.

While a desktop job runs, Agentic Studio asks Windows to stay awake through idle time. You can lock the screen or let the display turn off. The request ends when the worker exits. Keep the laptop plugged in for long jobs. If closing the lid triggers sleep, leave the lid open for the run. During sleep or hibernation, local work pauses until Windows wakes. If the worker exits before finishing, inspect the saved files and use recovery and retry for the interrupted stage.

The worker window reads only the recent end of the saved log. Individual logged messages are shortened when large, and oversized engine records are skipped so large tool output cannot build up in the desktop or runner log buffers.

Desktop runs use `codex --search exec --json --sandbox workspace-write ...`; model choice comes from your existing Codex configuration. No bypass or full-access flags are used. Each task's deployment authorization remains binding; a local build is not a published site.

Diagnostics: `node scripts/desktop-worker.mjs doctor`. Automated runtime tests are part of `npm test`. The explicitly invoked `node scripts/test-desktop-worker-live.mjs --run` uses the signed-in model for one temporary intake task, validates its real artifact, and removes that isolated task; it is not part of normal tests or app startup.

## Fast mode and building several websites at once

- **Fast mode** (default for new websites, see "Fast mode" in the website form): the worker runs each phase (Plan, Write, Build, Check, Release) in one AI session instead of starting a new session for every step. Every step is still claimed, saved and validated separately. Simple phases use lower reasoning effort. Untick it for the slower, thorough mode.
- **Up to 3 websites at once:** open the AI worker for each website (select the website, then AI worker) and start it. Each website has its own lock (`worker.lock` in its task folder), and a fourth worker waits until one finishes.

## Self-repair (auto-fix)

The desktop worker fixes common technical problems without asking the owner:

- **Sandbox-safe Node.** Codex is launched with `NODE_OPTIONS=--preserve-symlinks --preserve-symlinks-main` (existing options are kept), so `node workflow.mjs` inside the agent sandbox does not scan the user folder. This avoids `EPERM: operation not permitted, lstat 'C:\Users\<name>'` on some PCs.
- **Finishing saved handoffs.** If the agent saved its handoff file but could not run `workflow complete` itself, the desktop claims/completes the step and runs the same validation as always. A missing or invalid handoff is never accepted.
- **Automatic retries.** A step that fails for a technical reason (EPERM/EACCES, network, rate limits, timeouts, engine exit, no handoff) is retried up to 2 times in the same run. A temporary AI-service error waits 30 seconds and retries the session once. Real blockers (missing information, rejected evidence) still stop and ask the owner.
- **Crashed worker recovery.** A step left `running` by a previous desktop worker whose process is gone is reset and run again. Steps running in another live worker are never taken over.

## Automatic installs

agenticPower installs what it needs, without administrator rights:

- **Node.js**: when it is missing or older than 18, the app downloads the current LTS from nodejs.org, checks its SHA-256 against the official list, and unpacks it into `runtime/node`. That folder is put first on PATH for the app, the workers and the AI engine.
- **Codex AI engine**: when it is missing, the app installs `@openai/codex` with npm into `runtime/codex`. The owner still signs in once.
- **Browser**: if neither Microsoft Edge nor Google Chrome exists, Google Chrome is installed for the current user with winget.
- **Website packages**: the AI sandbox has no internet. Packages listed in a site's `package.json` are installed by the desktop before each step. The AI can also ask for packages in `artifacts/install-request.json` (`{"directory":"site","packages":["name@version"],"reason":"…"}`) and end with `workflow fail --reason "needs install: …"`. The desktop installs them and runs the step again. Only plain registry names are accepted (no URLs, git, file or path specs), at most 15 at a time, only into a folder inside the task, with install scripts disabled. Results go to `artifacts/install-result.json`.

The checks run when the app opens; a small window appears only if something is missing. Setup → "Install automatically" runs them on demand.

## Built-in runtime

The installer carries Node.js (official LTS, SHA-256 checked) and the Codex AI engine, so a new PC needs no downloads. Setup unpacks them into `runtime/node` and `runtime/codex`, and skips that step when the same versions are already installed. The app uses the built-in copies first. App auto-updates do not include the runtime, so they stay small; run a newer installer to update Node.js or Codex. The build prepares the runtime with `desktop/fetch-runtime.ps1`, cached outside synced folders in `%LOCALAPPDATA%\agenticPower-build\runtime-cache` (`-Refresh` downloads the newest versions). `build-installer.ps1 -NoRuntime` makes a small installer without it.
