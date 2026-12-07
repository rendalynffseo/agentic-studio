# Agentic Studio for Windows

Double-click **`Agentic Studio.exe`** in the workspace root, or use **`Start-Agentic.cmd`**. This is a native WPF desktop window with a native 3D office; it does not embed a browser, use Electron, or need the dashboard server.

Keep the executable in this workspace: it uses the adjacent queue scripts, `desktop/Theme.xaml`, templates, and `jobs/` directory. Requires Windows .NET Framework 4.x and Node.js 18+ on PATH. These were available on this computer when built.

## Use the office

**Office** opens by default: a 3D office with an executive office, meeting room, kitchen, game room, server & publishing room, reception, research lab, lounge, open workspace, and a wing of department offices: Research & SEO, Quality & Release, Design & Development, and Content. Every AI agent is a named person (for example Quinn handles intake, Paige planning, Riley research, Cora content, Devon development, Quincy quality review and Rex releases). The office fills the window. Click a person or their name tag and only their task panel slides in: their status, the task they handle, its step and stage, what is needed (if they need you), the result, who they receive work from and hand it to, and live activity. Close it with **×**. The website button at the top (name and progress) opens the website details and tools, and **Menu** has quick actions: website details, start or watch the AI team, publish, edit, new website and setup. Choose **Overview** for the complete stage list. Use **Setup** to check Node.js and open **AI worker** to check your Codex connection.

New tasks use a specialist team with one assigned worker per role: 14 core agents and up to four optional agents for blog strategy, blog writing, affiliate placement, and exact-content placement. Open **Agent team** for individual responsibilities, instructions, status, and handoff recipients. **Open AI worker** opens the native Start or continue, pause, stop, connection and live-log controls. The desktop launches a separate signed-in Codex process for each role; VS Code can remain closed. See [worker instructions](WORKER.md).

Existing queued tasks offer **Use specialist team** before execution begins. Active and completed tasks keep their existing assignments.

New tasks automatically choose from all 13 installed source templates. The choice appears as a **TEMPLATE SELECTED** event and `template-selection.json` deliverable. Include your preferred palette or layout in the task instructions to guide the selection. The planning agent reviews the choice before development. This behavior is supplied by the queue script, so the existing desktop executable picks it up without a rebuild.

### Moving around and agent status

Drag to rotate, right-drag (or Shift+drag) to move, and scroll or use **Zoom in** and **Zoom out**. Double-click or **Reset view** restores the full view. **Pause motion** stops the animation. Keyboard: arrows rotate, Shift+arrows move, +/- zoom, R resets, Esc clears the selection.

The **Camera** pin in the top-right corner of the office can be dragged: drop it on an agent to follow them close up, on a room to look inside it, or anywhere else to zoom in on that spot. Click it instead for a list of rooms and agents. The command bar shows what the camera is on; **Reset view** goes back to the whole office.

People follow the real workflow: the agent whose step is running walks to where they work (planning in the meeting room, intake at reception, everyone else at their desk in their department office), sits and types, and their monitor lights up (green tag). An agent whose step needs your input stands at their desk and waves (amber tag). Before any step has started the team waits in the lounge. Once the task has started every agent goes to their own desk: the one on the current step types, the others sit ready with their screen off. Content writing, blog writing and design run at the same time, so up to three agents type at once. Agents who finished get up and wander between the kitchen, game room and lounge.

Two staff members have their own routine: **Gus**, the security guard, watches the front entrance and walks a patrol through the hallway, server room and east wing; **Morgan**, the office manager, works in the executive office and walks over to check on whoever is working (or helps whoever needs your input). Click either one to follow them.

**Drag anything.** Drag a person (or their name tag) to pick them up and put them down anywhere; they stay for a moment, then walk back to what their task needs. Drag a desk, sofa, chair, table, plant, lamp, bookshelf, pool or ping-pong table, arcade machine or bean bag to rearrange the office; whoever works or sits there moves with it, and the layout is saved in `desktop/office-layout.json` for next time. Drag the Camera pin by its grip (the two lines on its left) and the agent card by its body to move them around the view. Dragging empty floor still rotates the view. **Put the furniture back** in the Camera pin menu restores the original layout. Lighting follows the time of day: daylight at midday, golden light at sunrise and sunset, and at night the room lamps, floor lamps, street lamps and car headlights come on. The Camera pin menu has **Lighting** to pick Daytime, Evening or Night instead. Characters cast soft shadows, breathe and blink; screens, arcade machines and server lights are animated, and cars drive past on the street. In the task panel, **Open live view** opens the station's live progress, and **Follow in the office** keeps the camera on that person. The selected task?s primary action is shown above Task tools. Expand Task tools to edit, deploy, or manage the task.

### Manage tasks

Use **Use my own text** to paste your own copy. Choose exact supplied content or supplied content with agent-written gap sections. Add multiple blocks and leave page/section on auto for the agent to decide placement. Saving requeues stage 06 and later checks; it does not publish changes. The same option is included in New task. See [user-content instructions](../templates/USER-CONTENT.md).

- **New task** opens a native website brief form. Enter the website name, business/topic, and offer. Creating a task initializes a real queue job.
- Click **Dock, Planning, Research, Review, Work, or Complete** to filter the agent handoffs. The number at a station is the number of unfinished stages assigned there; it is not a count of active AI processes.
- The top counters show completed stages, tasks actually marked running, and failed tasks needing attention. There are no simulated usage, ranking, or performance numbers.
- **More options → Edit website details** edits a job before execution starts. Saving a previously failed intake brief returns it to the queue.
- **Open folder** opens the actual job folder. Deliverables open as text in a native window; HTML is not executed.
- The app checks the job files every two seconds. Start the native AI worker for the selected job and watch its actual handoffs appear.

The native AI worker can execute tasks directly. Open **AI worker** in the sidebar, confirm sign-in, and click **Start or continue**. The worker streams output into the panel.

Like the CLI queue, use one writer/orchestrator at a time. The brief locks when any task has started or completed; ask the orchestrator to reopen intake before revising work that has already begun. The worker follows deployment_authorized in each task and stops with a real blocker if required access or permissions are missing.

## Draft more homepage content

In **Website tools → Edit website**, select **Homepage** and choose **Rewrite homepage with AI**. Choose a finished homepage length between 2,000 and 5,000 words. The range includes the existing homepage copy. The draft must bring the whole page into the selected range. **Use draft** places it in the editor. Repeating the action replaces the prior AI draft section, while the original homepage copy and links stay in place. Save the editable copy before previewing or publishing it. The tool respects supplied-only copy mode.

Enter an optional target search phrase. The draft proposes a search intent, SEO title, search description, and descriptive sections using approved internal page destinations. You can choose whether to apply the SEO title and description when you use the draft. Check facts and measure organic performance after publishing.

Use **AI provider** to switch between OpenAI Codex, DeepSeek, and Google Gemini. Choose a listed model or enter a supported model ID. **Save AI settings** remembers the provider and model on this PC. Codex uses your existing sign-in. For DeepSeek or Gemini, paste the provider's API key into the draft dialog. The app uses the key for that dialog without saving it to disk.

## Edit the header, menu, banner, and footer

Open **Website tools → Edit website** and choose a page. **Content** opens directly on the page’s headings, paragraphs, and links. Click the text you want to edit. **Header banner · all pages** and **Footer banner · all pages** let you choose one image and save it across the editable site. Choosing a new shared banner replaces the previous shared banner in the same position.

**Page settings** contains the per-page options for images, link destinations, site header, navigation menu, footer, and search appearance. Edit page text in **Content**. Each navigation menu card keeps its link text and address together.

In **Content ? Add to page**, add a heading, paragraph, image, or button. New blocks appear at the end of the page’s main content. **Preview in browser** opens a local view of the selected page with your unsaved edits. Click it again after making more changes to open a fresh preview. Use **Save changes** to keep your work in the editable copy, then **Deploy to Vercel** for Vercel.

## Optional SEO tools

In the website editor, **SEO tools** offers optional FAQ questions, matching FAQ schema, and WebPage schema based on the selected page’s title and canonical URL. It also lets you review and save `robots.txt`, `llms.txt`, and `llms-full.txt` in the editable site. The AI text files use saved pages and omit pages with `noindex`. Nothing is published by these tools.

## Deploy website edits

Use **Deploy to Vercel** in the editor, or **Publish website** / **Publish changes** in the main window. All tasks for the same domain share one website folder, so publishing from any of them publishes the same, latest website. The window lists existing projects on the connected Vercel team. Choose the intended project and connect it, then use **Create preview**. Agentic Studio shows Vercel's result with buttons to open or copy the URL. Production requires confirmation and shows any indexing issue that blocks publishing. The last successful preview and production links are saved separately in each task’s artifacts.

## Rebuild

Close Agentic Studio before rebuilding:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File desktop/build.ps1
```

The compiler is the Windows .NET Framework compiler; no dependency download or administrator installation is required. The executable is unsigned, so Windows may identify it as an unrecognized app when moved to another computer.

The native data/interoperability check is `Agentic Studio.exe --self-test`; it saves `desktop/self-test-result.txt`. Queue and local dashboard tests remain available with `npm test`.

`Agentic Studio.exe --scene-test` checks the office (walking routes, working, waiting, break and needs-input poses, monitors, agent card, camera limits) without changing jobs. `Agentic Studio.exe --office-preview` opens the office with sample statuses that change every few seconds. `desktop/check-ui.ps1` checks the native controls and briefly moves the mouse to exercise rotate, move, wheel zoom and selecting an agent.
