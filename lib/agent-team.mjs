import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
export const team=JSON.parse(fs.readFileSync(path.join(root,'config/agent-team.json'),'utf8'));
const classic=['queue','planning','setup','research','architecture','content','development','technical-seo','qa','release','measurement'].map(role=>role+'-agent');
export function teamTasks(brief){
 const specialist=brief.workflow_team==='specialist';
 return team.agents.filter(a=>specialist?(a.condition==='always'||a.condition==='blog'&&brief.blog_enabled===true||a.condition==='content'&&['provided','hybrid'].includes(brief.content_mode)&&brief.content_blocks?.length||a.condition==='affiliate'&&(brief.affiliate_links?.some(l=>l.url)||brief.affiliate_url)):classic.includes(a.agent)).map(a=>({id:a.id,agent:a.agent,title:a.title,station:a.station,responsibility:a.responsibility,instruction_file:a.instruction_file,required_outputs:specialist?a.required_outputs:[],status:'pending',attempts:0,artifact:`artifacts/${a.id}-${a.agent.replace(/-agent$/,'')}.json`}));
}
// Steps that only depend on earlier steps, not on each other, can run at the same time.
// Each still has its own handoff, validation and status; the next step waits for all of them.
// "passes" lists steps inside the group's span that the later members do not need: affiliate links depend on the
// copy and blog posts, but design does not depend on affiliate links, so design still runs with the writers and
// affiliate runs as soon as all of them are done.
export const PARALLEL_GROUPS = [{roles: ['content', 'blog-writing', 'design'], passes: ['affiliate']}];
const roleOf = agent => String(agent || '').replace(/-agent$/, '');
// The steps that may be worked on now: the first unfinished step, plus the unfinished members of its parallel group
// that follow it, stopping at the first step the group may not pass.
export function availableTasks(tasks) {
  const start = tasks.findIndex(t => t.status !== 'done');
  if (start < 0) return [];
  const group = PARALLEL_GROUPS.find(g => g.roles.includes(roleOf(tasks[start].agent)));
  if (!group) return [tasks[start]];
  const open = [];
  for (let i = start; i < tasks.length; i++) {
    const role = roleOf(tasks[i].agent);
    if (group.roles.includes(role)) { if (tasks[i].status !== 'done') open.push(tasks[i]); }
    else if (!group.passes.includes(role)) break;
  }
  return open;
}
export function agentPrompt(job,state,agent){
 const open=availableTasks(state.tasks),task=open.find(t=>t.agent===agent);
 if(!task)throw new Error('Only the next queued agent can receive an execution handoff');
 const profile=team.agents.find(a=>a.agent===agent);
 // Parallel steps get the handoffs finished before their group, never each other's unfinished work.
 const index=state.tasks.indexOf(open[0]),previous=state.tasks.slice(0,index).map(t=>t.artifact);
 const next=state.tasks.slice(state.tasks.indexOf(task)+1).find(t=>!open.includes(t));
 return [`Workspace: ${root}`,`Job directory: ${path.resolve(job)}`,`Assigned agent: ${agent}`,`Responsibility: ${profile?.responsibility||agent}`,`Read: ORCHESTRATOR.md, brief.json, state.json, ${profile?.instruction_file||'agents/roles.md'}`,`Prior handoffs: ${previous.join(', ')||'none; intake begins the workflow'}`,`Current status: ${task.status}. Inspect active work before resuming; never start a duplicate worker. Resolve a failed task before retrying.`,`When pending, claim: node workflow.mjs claim --job "${path.resolve(job)}" --agent ${agent}`,`Save handoff to ${task.artifact} using stage_id ${task.id} and agent ${agent}.`,`Required outputs: ${(task.required_outputs||[]).join(', ')||'Substantive role output and verification evidence'}`,`Complete verified work: node workflow.mjs complete --job "${path.resolve(job)}" --agent ${agent}`,`Pass to: ${next?.agent||'user; workflow complete'}. Execute only your assigned role, then report the handoff.`,`Do not deploy unless the brief authorizes it. Never invent checks, metrics, or completed work.`].join('\n');
}
