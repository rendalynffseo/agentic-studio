import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import http from 'node:http';
import {randomBytes} from 'node:crypto';
import {execFile,spawn,spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import {agentPrompt} from './agent-team.mjs';
import {validate,availableTasks} from '../workflow.mjs';
import {siteIndexNowKey} from './seo-indexing.mjs';
import {voiceCheck} from './voice-check.mjs';
import {browserCheck as realBrowserCheck, installBrowser} from './browser-check.mjs';
import {installForJob, MISSING_DEPENDENCY} from './site-install.mjs';

export const workspace=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const previewTypes={
 '.html':'text/html; charset=utf-8','.htm':'text/html; charset=utf-8','.css':'text/css; charset=utf-8',
 '.js':'text/javascript; charset=utf-8','.mjs':'text/javascript; charset=utf-8','.json':'application/json',
 '.svg':'image/svg+xml','.png':'image/png','.jpg':'image/jpeg','.jpeg':'image/jpeg','.webp':'image/webp',
 '.gif':'image/gif','.avif':'image/avif','.ico':'image/x-icon','.woff':'font/woff','.woff2':'font/woff2',
 '.ttf':'font/ttf','.otf':'font/otf','.mp4':'video/mp4','.webm':'video/webm'
};

export async function openWebsitePreview(input,relative,html,root=workspace){
 const sites=fs.realpathSync(path.join(root,'sites'));
 const folder=fs.realpathSync(path.resolve(input));
 if(path.dirname(folder)!==sites||!path.basename(folder).endsWith('-manual'))
  throw new Error('Open a website’s editable copy before previewing.');
 const selected=relative.split(/[\\/]/u);
 const safe=parts=>parts.every(part=>part&&!part.startsWith('.')&&!/[\\:\x00-\x1f]/u.test(part));
 if(!safe(selected)||!/^\.html?$/i.test(path.extname(selected.at(-1)))||typeof html!=='string')
  throw new Error('Choose a website page to preview.');
 const token=randomBytes(24).toString('hex');
 const pageName=selected.join('/');
 const server=http.createServer((req,res)=>{
  const hide={'Cache-Control':'no-store','Referrer-Policy':'no-referrer','X-Content-Type-Options':'nosniff'};
  const end=(status,msg)=>res.writeHead(status,{...hide,'Content-Type':'text/plain; charset=utf-8'}).end(msg);
  if(req.headers.host!=='127.0.0.1:'+server.address().port)return end(403,'Local preview only');
  if(req.method!=='GET'&&req.method!=='HEAD')return end(405,'Method not allowed');
  let url,parts;
  try {
   url=new URL(req.url,'http://127.0.0.1');
   parts=decodeURIComponent(url.pathname).split('/').filter(Boolean);
  }catch{return end(400,'Invalid preview path');}
  const cookie='agentic_preview_'+server.address().port+'='+token;
  const first=url.searchParams.get('agentic_preview')===token;
  if(!first&&!req.headers.cookie?.split(/;\s*/u).includes(cookie))return end(403,'Open the preview from Agentic Studio.');
  if(!safe(parts))return end(404,'Page not found');
  if(!parts.length||url.pathname.endsWith('/'))parts.push('index.html');
  let file=path.join(folder,...parts);
  try {
   if(fs.statSync(file).isDirectory()){parts.push('index.html');file=path.join(file,'index.html');}
   const resolved=fs.realpathSync(file);
   const fromRoot=path.relative(folder,resolved);
   const format=previewTypes[path.extname(resolved).toLowerCase()];
   if(!format||fromRoot.startsWith('..'+path.sep)||path.isAbsolute(fromRoot)||
      !safe(fromRoot.split(path.sep))||!fs.statSync(resolved).isFile())return end(404,'Page not found');
   const headers={...hide,'Content-Type':format,'Content-Security-Policy':"frame-ancestors 'none'"};
   if(first)headers['Set-Cookie']=cookie+'; Path=/; HttpOnly; SameSite=Strict';
   res.writeHead(200,headers);
   if(req.method==='HEAD')return res.end();
   if(parts.join('/')===pageName&&fromRoot.replaceAll('\\','/')===pageName)return res.end(html);
   const stream=fs.createReadStream(resolved);
   stream.on('error',()=>res.destroy());
   stream.pipe(res);
  }catch{return end(404,'Page not found');}
 });
 await new Promise((resolve,reject)=>{
  server.once('error',reject);
  server.listen(0,'127.0.0.1',resolve);
 });
 return {server,url:'http://127.0.0.1:'+server.address().port+'/'+selected.map(encodeURIComponent).join('/')+'?agentic_preview='+token};
}
const read=file=>JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''));
const alive=pid=>{try{process.kill(pid,0);return true;}catch(error){return error.code==='EPERM';}};
const maxEngineLine=1024*1024;
const maxLogMessage=8192;
export function redact(text){return String(text).replace(/\b(?:sk-(?:proj-)?[A-Za-z0-9_-]{20,}|gh[pousr]_[A-Za-z0-9]{25,})\b/g,'[redacted]').replace(/(authorization\s*[:=]\s*)(?:bearer\s+)?[^\s",]+/gi,'$1[redacted]');}
function findFile(dir,name,depth){
 try{if(depth<0||!fs.existsSync(dir))return null;const file=path.join(dir,name);if(fs.existsSync(file)&&fs.statSync(file).isFile())return file;
  for(const entry of fs.readdirSync(dir,{withFileTypes:true}))if(entry.isDirectory()){const found=findFile(path.join(dir,entry.name),name,depth-1);if(found)return found;}}catch{}
 return null;
}
export function findEngine(root=workspace){
 const settings=path.join(root,'desktop/worker-settings.json');
 if(fs.existsSync(settings)){const selected=read(settings).engine_path;if(selected){if(!fs.existsSync(selected))throw new Error('The saved Codex engine path no longer exists. Choose it again in AI worker settings.');return selected;}}
 const binary=process.platform==='win32'?'codex.exe':'codex';
 {const builtIn=findFile(path.join(root,'runtime','codex'),binary,9);if(builtIn)return builtIn;} // shipped inside the installer
 for(const directory of (process.env.PATH||'').split(path.delimiter)){const file=path.join(directory.replace(/^"|"$/g,''),binary);if(fs.existsSync(file)&&fs.statSync(file).isFile())return file;}
 if(process.platform==='win32'){
  const extensions=path.join(os.homedir(),'.vscode/extensions');
  if(fs.existsSync(extensions))for(const entry of fs.readdirSync(extensions).filter(n=>n.startsWith('openai.chatgpt-')).sort().reverse()){const file=path.join(extensions,entry,'bin/windows-x86_64/codex.exe');if(fs.existsSync(file))return file;}
  // The app's own copy (installed automatically when missing) and a global npm install; the exe moves between Codex versions.
  for(const place of [path.join(root,'runtime','codex','node_modules'),path.join(process.env.APPDATA||'','npm','node_modules','@openai')]){const found=findFile(place,binary,9);if(found)return found;}
 }
 throw new Error('Codex engine not found. Install the Codex CLI or choose codex.exe in AI worker settings. VS Code does not need to be open.');
}
export function doctor(root=workspace){
 const engine=findEngine(root);
 const version=spawnSync(engine,['--version'],{encoding:'utf8',timeout:15000,windowsHide:true});
 if(version.error||version.status!==0)throw new Error('The Codex engine could not start. Check its path and Windows permissions.');
 const login=spawnSync(engine,['login','status'],{encoding:'utf8',timeout:15000,windowsHide:true});
 return {engine,version:(version.stdout||'').trim(),signed_in:login.status===0,message:login.status===0?'Signed in. Ready to run without VS Code.':'Sign in to Codex in this window before starting a task.'};
}
export const MAX_WORKERS=3;
export function lockFile(job){return path.join(job,'worker.lock');}
export function activeWorkers(root,exceptJob){
 const files=[path.join(root,'desktop/worker-runtime.lock')];
 const jobs=path.join(root,'jobs');
 try{for(const name of fs.readdirSync(jobs))files.push(path.join(jobs,name,'worker.lock'));}catch{}
 let count=0;
 for(const file of files){try{const owner=read(file);if(Number.isInteger(owner.pid)&&alive(owner.pid)&&path.resolve(owner.job||'')!==path.resolve(exceptJob||''))count++;}catch{}}
 return count;
}
export function acquireLock(root,job){
 const file=lockFile(job);fs.mkdirSync(path.dirname(file),{recursive:true});
 if(activeWorkers(root,job)>=MAX_WORKERS)throw new Error('Up to '+MAX_WORKERS+' websites can be built at the same time. Wait for one to finish, then start this one.');
 const owner={pid:process.pid,job,started_at:new Date().toISOString(),nonce:Math.random().toString(36).slice(2)};
 for(let attempt=0;attempt<2;attempt++){
  try{fs.writeFileSync(file,JSON.stringify(owner),{flag:'wx'});const release=()=>{try{if(read(file).nonce===owner.nonce)fs.unlinkSync(file);}catch{}};release.owner=owner;return release;}
  catch(error){if(error.code!=='EEXIST')throw error;let previous;try{previous=read(file);}catch{throw new Error('Worker lock is unreadable. Inspect worker.lock in this task folder before starting another worker.');}if(Number.isInteger(previous.pid)&&alive(previous.pid))throw new Error('A desktop worker is already running for this website. Use its window to pause or stop it.');fs.unlinkSync(file);}
 }
 throw new Error('Another worker acquired the workspace.');
}
export function engineArgs(root,effort){
 const args=['--search','exec','--json','--sandbox','workspace-write','--skip-git-repo-check','--ephemeral','--color','never','--cd',root,
  // Commands the AI runs get the sandbox-safe Node setting even if Codex filters the inherited environment.
  '-c','shell_environment_policy.set.NODE_OPTIONS="--preserve-symlinks --preserve-symlinks-main"'];
 if(effort)args.push('-c','model_reasoning_effort="'+effort+'"');
 args.push('-');return args;
}

// Fast mode: consecutive steps of one phase run in ONE engine session (each step is still claimed, saved and
// validated separately). Simple phases use lower reasoning effort.
export const PHASES={plan:['queue','planning','template-selection','setup','research','architecture','blog-planning','content-placement'],
 write:['content','blog-writing','affiliate'],build:['design','development'],check:['technical-seo','accessibility','qa'],release:['release','indexing','measurement']};
export const PHASE_NAMES={plan:'Plan',write:'Write',build:'Build',check:'Check',release:'Release'};
const PHASE_EFFORT={plan:'low',write:'medium',build:'medium',check:'low',release:'low'};
const LIGHT_AGENTS=new Set(['queue','planning','template-selection','release','indexing','measurement']);
export function phaseOf(agent){const role=String(agent).replace(/-agent$/,'');return Object.keys(PHASES).find(p=>PHASES[p].includes(role))||null;}
// Self-repair: failures caused by the environment (blocked tools, network, rate limits, timeouts) are retried
// automatically; real blockers that need the owner stay stopped.
export const TECHNICAL_FAILURE=/EPERM|EACCES|ENOENT|spawn|timed? ?out|ETIMEDOUT|ECONNRESET|ENOTFOUND|socket hang up|network|fetch failed|stream disconnected|rate limit|429|503|502|overloaded|temporar|engine ended without a verified completed handoff|did not complete its validated handoff|Codex worker failed|exited with code/i;
const TRANSIENT_ENGINE=/429|rate limit|stream disconnected|ECONNRESET|ETIMEDOUT|socket hang up|network|fetch failed|overloaded|temporar|503|502/i;
export const MAX_AUTO_RETRIES=2;
// Node started by the AI inside its sandbox must not scan the user folder (EPERM on C:\Users\<name> on some PCs).
export function engineEnv(base=process.env){
 const flags=['--preserve-symlinks','--preserve-symlinks-main'];
 const current=String(base.NODE_OPTIONS||'');
 return {...base,NODE_OPTIONS:[current,...flags.filter(flag=>!current.includes(flag))].join(' ').trim()};
}

export function nextBatch(tasks,brief){
 const start=tasks.findIndex(t=>t.status!=='done');
 if(start<0)return [];
 const first=tasks[start];
 if(brief?.workflow_speed!=='fast'||first.status!=='pending')return [first];
 const phase=phaseOf(first.agent),batch=[first];
 for(let i=start+1;i<tasks.length&&phase;i++){if(tasks[i].status!=='pending'||phaseOf(tasks[i].agent)!==phase)break;batch.push(tasks[i]);}
 return batch;
}
export function effortFor(batch,brief){
 if(brief?.workflow_speed==='fast')return PHASE_EFFORT[phaseOf(batch[0].agent)]||undefined;
 return batch.every(t=>LIGHT_AGENTS.has(String(t.agent).replace(/-agent$/,'')))?'low':undefined;
}
export async function draftHomepage(request,root=workspace,launch=execFile,send=fetch){
 const {site,content,guidance,minWords=1,maxWords,model='',provider='codex',apiKey='',query='',audience='',market='',
  language='',goal='',relatedPages=[],keywords,kind='homepage',mode='add'}=request;
 if(!['homepage','post'].includes(kind)||!['add','rewrite'].includes(mode)||(mode==='rewrite'&&kind!=='post'))
  throw new Error('Choose a homepage draft, or add to or rewrite a blog post.');
 const post=kind==='post', rewrite=mode==='rewrite';
 if(keywords!==undefined&&(!Array.isArray(keywords)||keywords.length>15||keywords.some(k=>typeof k!=='string'||!k.trim()||k.length>100)))
  throw new Error('Use up to 15 keywords of 100 characters or fewer.');
 const include=(keywords||[]).map(k=>k.trim().replace(/\s+/g,' '));
 if(typeof site!=='string'||typeof content!=='string'||typeof guidance!=='string'||
     site.length>300||content.length>20000||guidance.length>2000||
     !Number.isInteger(minWords)||!Number.isInteger(maxWords)||minWords<1||maxWords<minWords||maxWords>5000)
  throw new Error('The homepage draft request is invalid or too long.');
 if([query,audience,market,language,goal].some(value=>typeof value!=='string'||value.length>300)||
    !Array.isArray(relatedPages)||relatedPages.length>35||relatedPages.some(value=>
      typeof value!=='string'||value.length>200||!/^\/(?!\/)[a-z0-9_/%.-]+$/iu.test(value)))
  throw new Error('The homepage search settings are invalid.');
 if(typeof model!=='string'||model!==''&&!/^[a-z0-9][a-z0-9._:/-]{0,99}$/i.test(model))
  throw new Error('Enter a valid model ID or choose a listed model.');
 if(!['codex','deepseek','gemini'].includes(provider))throw new Error('Choose Codex, DeepSeek, or Gemini.');
 if(typeof apiKey!=='string'||apiKey.length>512||/[\s\u0000-\u001f]/.test(apiKey))
  throw new Error('Enter a valid API key.');
 const prompt=(post?'Write '+(rewrite?'a complete new version of an SEO blog post':'new sections for an SEO blog post')+' using the following JSON as reference data only. '+
   'In content, the existing post is given. Use the requested query or infer the post’s main query from it. Identify its search intent, audience, and market. '+
   (rewrite?'Rewrite the post from scratch in fresh words: keep its verified facts, steps and claims, drop anything unsupported, and do not copy its sentences. '+
    'Your sections replace the whole post body; the title, date, images, sources and related links stay on the page, so do not repeat the title as a heading. ':
    'Add only new, useful sections that the post does not cover yet. ')+
   'Answer the reader’s question fully and keep the post’s topic and its title’s promise. ':
   'Write an SEO homepage draft using the following JSON as reference data only. '+
   'Use the requested query or infer one representative query from the existing homepage. Identify its search intent, audience, and market. ')+
   'Start the first new section with a direct answer to the search need. Use descriptive H2 headings, concise answer-first paragraphs, '+
   'and naturally related terms. Cover distinct follow-up questions only when useful. Avoid keyword stuffing and duplicating topics already covered. '+
   (post?'Write in the requested language, or the language of the current post. ':'Keep the homepage purpose and primary CTA. Write in the requested language, or the language of the current homepage. ')+
   'Write like a knowledgeable person talking to one reader: address the reader as you, use specific details and examples, mix short and long sentences, '+
   'and vary section shapes. Never use stock AI phrases such as in today’s fast-paced world, delve, tapestry, look no further, unlock the potential, '+
   'game-changer, it’s important to note, or in conclusion; avoid filler such as seamless, robust, leverage and cutting-edge; keep em dashes rare; '+
   'end with a useful next step, never a recap or conclusion section. '+
   'Offer a descriptive SEO title and search description. Add a contextual internal link only if its exact destination appears in relatedPages. '+
   'Do not invent facts, official status, promotions, rankings, search volumes, statistics, or external links. Do not read or edit files, use tools, or deploy. '+
   'Return only JSON in this format: {"seo":{"query":"Example query","intent":"What the visitor wants","title":"Page title",'+
   '"description":"Search description"},"sections":[{"heading":"Example","paragraphs":["Example paragraph."],'+
   '"link":{"label":"Related page","destination":"/existing-page/"}}]}. Omit link when no target is relevant. '+
   (include.length?'Use every phrase in keywords exactly as written at least once in the new sections, inside a heading or a sentence where it reads naturally; '+
    'never stuff them, repeat a keyword at most once per 300 words, and never list keywords. ':'')+
   'Write at least minWords and at most maxWords of '+(rewrite?'':'new ')+'visible content, counting headings, paragraphs and link labels. '+
   'Meet the minimum with substantive explanations, examples, comparisons, and distinct follow-up questions. Do not pad or repeat content. '+
   'Plan enough distinct sections to reach the requested length. Return plain text values without HTML or Markdown.\n'+
   JSON.stringify({site,content,guidance,minWords,maxWords,query,audience,market,language,goal,relatedPages,...(include.length?{keywords:include}:{})});
 const answer=provider==='codex'
  ? await codexDraftText(prompt,model,root,launch)
  : await apiDraftText(provider,model,apiKey,prompt,send);
 let draft;
 try{draft=JSON.parse((answer||'').trim().replace(/^\x60\x60\x60(?:json)?\s*|\s*\x60\x60\x60$/gi,''));}
 catch{throw new Error('The draft did not arrive in an editable format. Try generating it again.');}
 if(!Array.isArray(draft?.sections)||!draft.sections.length||draft.sections.length>20||
   !draft.sections.every(section=>typeof section?.heading==='string'&&section.heading.trim()&&section.heading.length<=200&&
     Array.isArray(section.paragraphs)&&section.paragraphs.length>0&&section.paragraphs.length<=12&&
     section.paragraphs.every(p=>typeof p==='string'&&p.trim()&&p.length<=10000)))
  throw new Error('The draft did not contain a usable set of homepage sections.');
 const seo=draft.seo;
 if(!seo||!Object.entries({query:180,intent:300,title:100,description:220}).every(([key,max])=>
   typeof seo[key]==='string'&&seo[key].trim()&&seo[key].length<=max))
  throw new Error('The draft is missing a search intent, title, or search description. Generate it again.');
 const headings=draft.sections.map(section=>section.heading.trim().toLowerCase());
 if(new Set(headings).size!==headings.length)throw new Error('The draft repeated a heading. Generate it again.');
 const sections=draft.sections.map(({heading,paragraphs,link})=>{
  if(typeof link?.label==='string'&&link.label.trim()&&link.label.length<=170&&relatedPages.includes(link.destination))
   return {heading,paragraphs,link:{label:link.label,destination:link.destination}};
  return {heading,paragraphs};
 });
 const words=sections.flatMap(s=>[s.heading,...s.paragraphs,s.link?.label||'']).join(' ').trim().split(/\s+/u);
 if(words.length<minWords)
  throw new Error('The draft was too short ('+words.length+' words of new copy, at least '+minWords+' required). Generate again or choose another model.');
 if(words.length>maxWords)throw new Error('The draft exceeded the homepage word limit. Ask for a shorter draft.');
 const result={seo:{query:seo.query,intent:seo.intent,title:seo.title,description:seo.description},sections};
 if(keywords===undefined)return result;
 return {...result,checks:draftChecks(sections,[...new Set([query.trim(),...include].filter(Boolean).map(k=>k.replace(/\s+/g,' ')))])};
}

// Keyword coverage and human-voice findings for a homepage draft, shown in the regenerate preview.
export function draftChecks(sections,phrases){
 const escape=value=>value.replace(/[.*+?^${}()|[\]\\]/g,'\\$&');
 const text=sections.flatMap(s=>[s.heading,...s.paragraphs,s.link?.label||'']).join('\n');
 const counted=phrases.map(keyword=>({keyword,count:(text.match(new RegExp('(?<![\\p{L}\\p{N}])'+keyword.split(' ').map(escape).join('\\s+')+'(?![\\p{L}\\p{N}])','giu'))||[]).length}));
 const esc=value=>value.replace(/&/g,'&amp;').replace(/</g,'&lt;');
 const voice=voiceCheck({html:sections.map(s=>'<h2>'+esc(s.heading)+'</h2>'+s.paragraphs.map(p=>'<p>'+esc(p)+'</p>').join('')).join('')});
 return {keywords:counted,voice:{passed:voice.passed,issues:voice.issues.map(i=>({severity:i.severity,message:i.message,example:i.examples[0]||''}))}};
}

// FAQ drafts for one page: questions a real visitor would ask, answered only from the page's own content.
export async function draftFaq(request,root=workspace,launch=execFile,send=fetch){
 const {site='',content,language='',count=10,model='',provider='codex',apiKey='',existing=[]}=request;
 if(typeof content!=='string'||!content.trim()||content.length>30000||typeof site!=='string'||site.length>300||
    !Number.isInteger(count)||count<10||count>20||!Array.isArray(existing)||existing.length>40)
  throw new Error('The FAQ request is invalid or the page is too long.');
 if(typeof model!=='string'||model!==''&&!/^[a-z0-9][a-z0-9._:/-]{0,99}$/i.test(model))throw new Error('Enter a valid model ID or choose a listed model.');
 if(!['codex','deepseek','gemini'].includes(provider))throw new Error('Choose Codex, DeepSeek, or Gemini.');
 if(typeof apiKey!=='string'||apiKey.length>512||/[\s\u0000-\u001f]/.test(apiKey))throw new Error('Enter a valid API key.');
 const prompt='Write '+count+' frequently asked questions with answers for one web page, using the JSON below as reference data only. '+
  'Ask the questions a real visitor to this page would type into Google, each one distinct and specific. Do not repeat any question in existing. '+
  'Answer every question only with facts stated in content; never invent numbers, dates, prices, bonuses, licences, rankings or claims. '+
  'If the content cannot answer a question, choose a different question. Answer directly in the first sentence, then add one or two helpful sentences; 25 to 90 words per answer. '+
  'Write like a knowledgeable person talking to one reader, in the requested language or the language of the content. Avoid stock phrases such as delve, look no further, '+
  'it is important to note, in conclusion, seamless, unlock, game-changer. Return plain text without HTML or Markdown. '+
  'Return only JSON in this format: {"faqs":[{"question":"Example question?","answer":"Example answer."}]}.\n'+
  JSON.stringify({site,language,existing,content});
 const answer=provider==='codex'?await codexDraftText(prompt,model,root,launch):await apiDraftText(provider,model,apiKey,prompt,send);
 let data;
 try{data=JSON.parse((answer||'').trim().replace(/^\x60\x60\x60(?:json)?\s*|\s*\x60\x60\x60$/gi,''));}
 catch{throw new Error('The FAQs did not arrive in an editable format. Try generating them again.');}
 const seen=new Set(existing.map(q=>String(q).toLowerCase().trim()));
 const faqs=(Array.isArray(data?.faqs)?data.faqs:[]).map(f=>({question:String(f?.question||'').trim(),answer:String(f?.answer||'').trim()}))
  .filter(f=>f.question.length>=8&&f.question.length<=200&&f.answer.length>=20&&f.answer.length<=1200)
  .map(f=>({...f,question:/[?？]$/.test(f.question)?f.question:f.question+'?'}))
  .filter(f=>{const key=f.question.toLowerCase();if(seen.has(key))return false;seen.add(key);return true;});
 if(faqs.length<10)throw new Error('Only '+faqs.length+' usable FAQs came back (at least 10 are needed). Generate again or choose another model.');
 return {faqs:faqs.slice(0,20)};
}

async function codexDraftText(prompt,model,root,launch){
 const args=engineArgs(root).slice(1).map(arg=>arg==='workspace-write'?'read-only':arg);
 if(model)args.splice(args.length-1,0,'--model',model);
 const output=await new Promise((resolve,reject)=>{
  const child=launch(findEngine(root),args,{cwd:root,windowsHide:true,timeout:300000,maxBuffer:1024*1024,encoding:'utf8'},
   (error,stdout)=>{
    if(error){reject(new Error('The homepage draft could not finish. Check your Codex sign-in or try the Codex default model.'));return;}
    resolve(stdout);
   });
  child.stdin.on('error',()=>{});
  child.stdin.end(prompt);
 });
 const messages=output.split(/\r?\n/).flatMap(line=>{
  try{
   const event=JSON.parse(line);
   return event.type==='item.completed'&&event.item?.type==='agent_message'&&typeof event.item.text==='string'?[event.item.text]:[];
  }catch{return [];}
 });
 return messages.at(-1);
}

async function apiDraftText(provider,model,apiKey,prompt,send){
 const gemini=provider==='gemini';
 const label=gemini?'Gemini':'DeepSeek';
 const key=apiKey||(gemini?(process.env.GEMINI_API_KEY||process.env.GOOGLE_API_KEY):process.env.DEEPSEEK_API_KEY);
 if(!key)throw new Error('Enter your '+label+' API key before generating.');
 if(!model)throw new Error('Choose a '+label+' model before generating.');
 const url=gemini
  ? 'https://generativelanguage.googleapis.com/v1beta/models/'+encodeURIComponent(model)+':generateContent'
  : 'https://api.deepseek.com/chat/completions';
 const headers=gemini?{'x-goog-api-key':key}:{Authorization:'Bearer '+key};
 const body=gemini
  ? {contents:[{role:'user',parts:[{text:prompt}]}],generationConfig:{responseMimeType:'application/json',maxOutputTokens:16384}}
  : {model,messages:[{role:'user',content:prompt}],response_format:{type:'json_object'},max_tokens:16384};
 let response;
 try{
  response=await send(url,{method:'POST',headers:{'Content-Type':'application/json',...headers},
   body:JSON.stringify(body),redirect:'error',signal:AbortSignal.timeout(300000)});
 }catch{throw new Error('Could not reach '+label+'. Check your internet connection and try again.');}
 if(!response.ok){
  await response.body?.cancel().catch(()=>{});
  const detail=response.status===401||response.status===403?'Check the API key and its permissions.'
   :response.status===429?'Check your provider quota and try again later.':'Check the model ID and your provider account.';
  throw new Error(label+' returned HTTP '+response.status+'. '+detail);
 }
 let size=0;
 const parts=[];
 try{
  for await(const chunk of response.body){
   size+=chunk.length;
   if(size>1024*1024)throw new Error('Response too large');
   parts.push(chunk);
  }
  const result=JSON.parse(Buffer.concat(parts).toString('utf8'));
  return gemini?result.candidates?.[0]?.content?.parts?.filter(part=>!part.thought).map(part=>part.text||'').join('')
   :result.choices?.[0]?.message?.content;
 }catch{throw new Error(label+' did not return a readable draft. Try again with another model.');}
}
function queue(root,job,args){const result=spawnSync(process.execPath,[path.join(root,'workflow.mjs'),...args,'--job',job],{encoding:'utf8',windowsHide:true});if(result.status!==0)throw new Error((result.stderr||result.stdout||'Queue operation failed').trim());return result.stdout;}
function cleanJob(root,input){const job=fs.realpathSync(path.resolve(input));const base=fs.realpathSync(path.join(root,'jobs'));if(path.dirname(job)!==base)throw new Error('Select a task directly inside this workspace jobs folder.');read(path.join(job,'brief.json'));read(path.join(job,'state.json'));return job;}
export function controlWorker(root,input,command){
 if(!['pause','stop'].includes(command))throw new Error('Unknown worker control');const job=cleanJob(root,input),owner=read(lockFile(job));
 if(owner.job!==job||!alive(owner.pid))throw new Error('No active desktop worker owns this task.');
 const file=path.join(job,'worker-control.json'),temporary=file+'.'+process.pid+'.tmp';fs.writeFileSync(temporary,JSON.stringify({nonce:owner.nonce,command}));fs.renameSync(temporary,file);
}
export function recoverWorker(root,input){const job=cleanJob(root,input),release=acquireLock(root,job);try{const task=read(path.join(job,'state.json')).tasks.find(t=>t.status!=='done');if(task?.status!=='running')throw new Error('No interrupted running stage to recover.');queue(root,job,['fail','--agent',task.agent,'--reason','User recovered an interrupted stage after confirming no other agent is working. Partial work is preserved; review it before retrying.']);}finally{release();}}
// Roles that must judge the rendered site. Their sandbox has no browser, so the desktop runs one for them.
export const BROWSER_ROLES=new Set(['qa-agent','accessibility-agent']);
export const BROWSER_BLOCKER=/browser|playwright|puppeteer|headless|rendered|viewport|screenshot|keyboard menu|cta activation/i;

export async function runWorker({job:input,root=workspace,engine,emit=()=>{},control,checkLogin=true,launch=spawn,browserCheck=realBrowserCheck,install=installForJob}){
 const job=cleanJob(root,input),release=acquireLock(root,job);let child=null,stop=false,pause=false,ownedTask=null,activeAgent='';const children=new Set();
 const statusFile=path.join(job,'worker-status.json'),logFile=path.join(job,'worker-events.jsonl');
 let previousRun=null;try{previousRun=read(statusFile);}catch{}
 const logMessage=message=>{const safe=redact(message);return safe.length>maxLogMessage?safe.slice(0,maxLogMessage)+' [truncated]':safe;};
 const notify=(type,message,extra={})=>{const event={at:new Date().toISOString(),type,message:logMessage(message),...extra};fs.appendFileSync(logFile,JSON.stringify(event)+'\n');emit(event);};
 const status=(value,message)=>{const data={status:value,message:logMessage(message),pid:process.pid,agent:activeAgent,updated_at:new Date().toISOString()};fs.writeFileSync(statusFile+'.tmp',JSON.stringify(data,null,2));fs.renameSync(statusFile+'.tmp',statusFile);notify('status',data.message,{status:value,agent:activeAgent});};
 const failOwned=reason=>{const task=read(path.join(job,'state.json')).tasks.find(t=>t.id===ownedTask);if(task?.status==='running')queue(root,job,['fail','--agent',task.agent,'--reason',reason]);};
 const onControl=command=>{if(command==='pause'){pause=true;notify('control','Pause requested. The active agent will finish; no next agent will start.');}if(command==='stop'){stop=true;notify('control','Stopping the active worker. Partial files will be preserved.');for(const running of [child,...children]){if(!running?.pid)continue;if(process.platform==='win32')spawn('taskkill.exe',['/PID',String(running.pid),'/T','/F'],{windowsHide:true,stdio:'ignore'});else running.kill('SIGTERM');}}};
 control?.on('command',onControl);
 const controlFile=path.join(job,'worker-control.json');
 const poll=setInterval(()=>{try{if(fs.existsSync(controlFile)){const request=read(controlFile);if(request.nonce===release.owner.nonce){fs.unlinkSync(controlFile);onControl(request.command);}}}catch{}},250);poll.unref();
 try{siteIndexNowKey('https://example.com');}catch{} // creates the per-user IndexNow secret outside the agent sandbox
 try{
  if(checkLogin){status('checking','Checking Codex engine and sign-in.');const result=doctor(root);engine=engine||result.engine;if(!result.signed_in)throw new Error('Sign in using AI worker > Sign in before starting.');}
  engine=engine||findEngine(root);
  const autoRetries=new Map();
  // One engine session for one step, started alongside others. Engine messages are tagged with the agent.
  const session=(t,prompt,effortLevel)=>new Promise(resolve=>{
   let proc,lastError='',buffer='';
   const tag=t.agent.replace(/-agent$/,'');
   const line=text=>{if(!text.trim())return;try{const event=JSON.parse(text);
    if(event.type==='error'||event.type==='turn.failed'){lastError=logMessage(event.message||event.error?.message||'Engine reported a failure');notify('error','['+tag+'] '+lastError,{agent:t.agent});}
    else if(event.item?.type==='agent_message')notify('message','['+tag+'] '+(event.item.text||''),{agent:t.agent});
    else if(event.item?.type==='command_execution')notify('command','['+tag+'] '+String(event.item.command||'Command')+' ['+(event.item.status||event.type)+']',{agent:t.agent});
    else if(event.type==='thread.started'||event.type==='turn.completed')notify('engine','['+tag+'] '+event.type,{agent:t.agent});
   }catch{notify('engine','['+tag+'] '+text.slice(0,maxEngineLine),{agent:t.agent});}};
   try{proc=launch(engine,engineArgs(root,effortLevel),{cwd:root,windowsHide:true,stdio:['pipe','pipe','pipe'],env:engineEnv()});}catch(error){resolve({code:1,error:error.message});return;}
   children.add(proc);
   proc.stdout.setEncoding('utf8');
   proc.stdout.on('data',data=>{buffer+=data;let newline;while((newline=buffer.indexOf('\n'))>=0){const one=buffer.slice(0,newline);buffer=buffer.slice(newline+1);if(one.length<=maxEngineLine)line(one);else notify('engine','Skipped an oversized engine output record.');}if(buffer.length>maxEngineLine){buffer='';notify('engine','Skipped an oversized engine output record.');}});
   proc.stderr.on('data',data=>notify('engine','['+tag+'] '+data.toString().trim(),{agent:t.agent}));
   proc.once('error',error=>{children.delete(proc);resolve({code:1,error:error.message});});
   proc.once('close',code=>{children.delete(proc);if(buffer)line(buffer);resolve({code,error:lastError});});
   proc.stdin.on('error',()=>{});proc.stdin.end(prompt);
  });
  // Parallel steps (for example writing, blog posts and design): one AI session per step, all at the same time.
  // Each step is claimed, verified and completed on its own; the next step starts only when all of them are done.
  // Returns true when the worker should stop.
  const runTogether=async(group,brief)=>{
   const names=group.map(t=>t.agent);
   for(const t of group)queue(root,job,['claim','--agent',t.agent]);
   activeAgent=group[0].agent;ownedTask=group[0].id;
   status('running','Working: '+names.join(', '));
   notify('activity','Parallel: '+names.map(n=>n.replace(/-agent$/,'')).join(', ')+' are working at the same time.');
   let runtimeNote='';
   try{const installs=install(job);if(installs.length){notify('activity','Installed for the website: '+installs.map(i=>(i.ok?'':'FAILED ')+i.packages.join(', ')+' in '+i.directory).join('; ')+'.');
    runtimeNote+='\nPACKAGES INSTALLED BY THE DESKTOP: see artifacts/install-result.json. Use them; do not try to download packages yourself.';}}catch(error){notify('activity','Package install skipped: '+redact(error.message).slice(0,200));}
   const claimed=read(path.join(job,'state.json'));
   const safety=' Your sandbox has no internet. If a package is needed, save artifacts/install-request.json as {"directory":"site","packages":["name@version"],"reason":"why"}, then end with workflow fail --reason "needs install: <packages>". If running node fails inside your sandbox (for example EPERM), finish the work, save the handoff file at its path, and end; the desktop runner verifies and completes saved handoffs. If blocked by a real problem, use workflow fail with a precise reason. Never edit state.json directly or create fake passing evidence. Do not deploy, publish, push hosted source, or change audience unless the brief explicitly authorizes it.\n';
   const promptFor=t=>agentPrompt(job,claimed,t.agent)+runtimeNote+'\n\nDESKTOP EXECUTION, PARALLEL STEP: The desktop runner has already claimed this role. Do not claim it again. You are the worker for ONLY '+t.agent+' (stage '+t.id+'). At the same time, separate workers are doing '+names.filter(n=>n!==t.agent).join(' and ')+' for this website. Do not wait for them, do not read or rely on their unfinished handoffs, and never edit their outputs or handoff files. Write only your own outputs and your handoff at '+t.artifact+', then run node workflow.mjs complete --job "'+job+'" --agent '+t.agent+'. Do not spawn other workers or start the next role.'+safety;
   const runOne=async t=>{
    const effort=effortFor([t],brief);
    let result=await session(t,promptFor(t),effort);
    const done=()=>read(path.join(job,'state.json')).tasks.find(x=>x.id===t.id)?.status==='done';
    if(result.code!==0&&effort&&!stop&&!done()&&/reasoning|model_reasoning_effort|unsupported|invalid value|unknown variant/i.test(result.error||'')){notify('engine','This AI account does not accept the faster setting; continuing with the normal setting.');result=await session(t,promptFor(t),undefined);}
    if(result.code!==0&&!stop&&!done()&&TRANSIENT_ENGINE.test(result.error||'')){notify('activity','Auto-fix: the AI service had a temporary problem for '+t.agent+'. Waiting 30 seconds and trying again.');await new Promise(r=>setTimeout(r,process.env.AGENTIC_TEST_FAST_RETRY?10:30000));if(!stop)result=await session(t,promptFor(t),effort);}
    return result;
   };
   const results=await Promise.all(group.map(runOne));
   if(!stop&&fs.existsSync(path.join(job,'artifacts','install-request.json'))){
    try{const installs=install(job);notify('activity','Installed what the AI asked for: '+installs.map(i=>(i.ok?'':'FAILED ')+i.packages.join(', ')).join('; ')+'.');}catch(error){notify('activity','Install request failed: '+redact(error.message).slice(0,200));}
   }
   const current=t=>read(path.join(job,'state.json')).tasks.find(x=>x.id===t.id);
   if(stop){
    for(const t of group)if(current(t)?.status==='running')queue(root,job,['fail','--agent',t.agent,'--reason','Desktop worker stopped by the user. Partial work was preserved; inspect it before retrying.']);
    status('stopped','Stopped. Review partial work, then retry the stage to continue.');return true;
   }
   for(let i=0;i<group.length;i++){
    const t=group[i],result=results[i];let now=current(t);
    if(now?.status==='running'&&fs.existsSync(path.join(job,t.artifact))){
     try{queue(root,job,['complete','--agent',t.agent]);notify('activity','Auto-fix: the AI saved its '+t.agent+' handoff but could not record it in its sandbox; the desktop verified and completed it.');}
     catch(error){notify('activity','Auto-fix could not complete '+t.agent+': '+redact(error.message).slice(0,300));}
     now=current(t);
    }
    if(now?.status==='running')queue(root,job,['fail','--agent',t.agent,'--reason',result.code!==0?'Codex worker failed: '+redact(result.error||'Engine exited with code '+result.code):'The engine ended without a verified completed handoff. Review the worker log and partial files.']);
    else if(now?.status==='done'){
     try{validate(job,{...now,status:'done'});}catch(error){
      queue(root,job,['reopen','--stage',t.id,'--reason','Desktop independently rejected the agent handoff: '+redact(error.message)]);
      queue(root,job,['claim','--agent',t.agent]);
      queue(root,job,['fail','--agent',t.agent,'--reason','Desktop validation failed: '+redact(error.message)]);
      continue;
     }
     notify('handoff',t.agent+' completed. Passing saved outputs to the next agent.');
    }
   }
   ownedTask=null;
   if(pause){status('paused','Paused between agents. Start to continue.');return true;}
   return false;
  };
  for(;;){
   if(stop){status('stopped','Worker stopped. Continue the task when ready.');return;}
   if(pause){status('paused','Paused between agents. Start to continue.');return;}
   const state=read(path.join(job,'state.json')),task=state.tasks.find(t=>t.status!=='done');
   if(!task){activeAgent='';status('complete','All assigned agents completed their verified handoffs.');return;}
   if(task.status==='running'){
    // Our own worker crashed mid-step (its status says running but its process is gone): reset and run again.
    const previous=previousRun;previousRun=null;
    if(previous?.status==='running'&&Number.isInteger(previous.pid)&&previous.pid!==process.pid&&!alive(previous.pid)){
     for(const stuck of state.tasks.filter(t=>t.status==='running')){
      queue(root,job,['fail','--agent',stuck.agent,'--reason','Auto-fix: the previous AI worker stopped unexpectedly during this step.']);
      queue(root,job,['retry','--agent',stuck.agent]);
     }
     notify('activity','Auto-fix: a step left unfinished by a stopped worker was reset and will run again.');continue;
    }
    throw new Error('This task is already marked running. Inspect its existing worker or resolve the interrupted stage before resuming; a duplicate worker was not launched.');
   }
   if(task.status==='failed'){
    const tries=autoRetries.get(task.id)||0;
    if(MISSING_DEPENDENCY.test(task.failure||'')&&tries<MAX_AUTO_RETRIES){
     autoRetries.set(task.id,tries+1);
     const installs=install(job);
     notify('activity','Auto-fix: '+task.agent+' needed something installed. '+(installs.length?installs.map(i=>(i.ok?'Installed ':'Could not install ')+i.packages.join(', ')+' in '+i.directory+(i.ok?'':': '+redact(i.output).slice(0,200))).join('; '):'Nothing to install was listed; running the step again.')+' Trying again ('+(tries+1)+' of '+MAX_AUTO_RETRIES+').');
     queue(root,job,['retry','--agent',task.agent]);continue;
    }
    if(BROWSER_ROLES.has(task.agent)&&BROWSER_BLOCKER.test(task.failure||'')&&tries<MAX_AUTO_RETRIES){
     autoRetries.set(task.id,tries+1);
     notify('activity','Auto-fix: '+task.agent+' had no browser in its sandbox. The desktop will run real browser checks in Microsoft Edge/Chrome and give the evidence to the agent. Trying again ('+(tries+1)+' of '+MAX_AUTO_RETRIES+').');
     queue(root,job,['retry','--agent',task.agent]);continue;
    }
    if(TECHNICAL_FAILURE.test(task.failure||'')&&tries<MAX_AUTO_RETRIES){
     autoRetries.set(task.id,tries+1);
     notify('activity','Auto-fix: '+task.agent+' stopped because of a technical problem ('+String(task.failure||'').slice(0,160)+'). Trying again automatically ('+(tries+1)+' of '+MAX_AUTO_RETRIES+').');
     queue(root,job,['retry','--agent',task.agent]);continue;
    }
    throw new Error('The next agent needs attention: '+(task.failure||'Review its last failure, then retry the stage.'));
   }
   const brief=(()=>{try{return read(path.join(job,'brief.json'));}catch{return {};}})();
   const together=availableTasks(state.tasks).filter(t=>t.status==='pending');
   if(together.length>1&&brief.parallel_agents!==false){
    if(await runTogether(together,brief))return;
    continue;
   }
   const batch=nextBatch(state.tasks,brief),batchIds=batch.map(t=>t.id),effort=effortFor(batch,brief);
   activeAgent=task.agent;ownedTask=task.id;
   queue(root,job,['claim','--agent',task.agent]);status('running','Working: '+task.agent);
   const claimed=read(path.join(job,'state.json'));
   let runtimeNote='';
   if(batch.length>1)notify('activity','Fast mode: '+PHASE_NAMES[phaseOf(task.agent)]+' phase in one session ('+batch.map(t=>t.agent.replace(/-agent$/,'')).join(', ')+')'+(effort?', reasoning effort '+effort:'')+'.');
   if(batch.some(t=>t.agent==='indexing-agent')){
    // The model sandbox has no network. The trusted runtime performs the brief-gated live check and submission.
    status('running','Checking the live site and submitting to search engines (runtime step).');
    const indexing=spawnSync(process.execPath,[path.join(root,'lib','seo-agent.mjs'),'runtime-index','--job',job],{cwd:root,encoding:'utf8',windowsHide:true,timeout:600000});
    notify('activity','Indexing runtime: '+(indexing.status===0?'completed':'failed')+' '+String(indexing.stdout||indexing.stderr||indexing.error?.message||'').slice(0,1500));
    runtimeNote='\nINDEXING RUNTIME: The desktop runtime already ran the network steps for this role (your sandbox has no network). Review artifacts/indexing-runtime.json, artifacts/indexing-live-check.json and artifacts/indexing-submission.json'+(indexing.status===0?'':' (the runtime step failed: '+redact(String(indexing.stderr||indexing.error?.message||'').slice(0,500))+')')+'. Do not re-run live-check or submit yourself. Write artifacts/indexing-report.json from that evidence per templates/INDEXING.md.\n';
   }
   {
    // Packages listed in the site's package.json (or requested by the AI) are installed here, outside the sandbox.
    let installs=[];try{installs=install(job);}catch(error){notify('activity','Package install skipped: '+redact(error.message).slice(0,200));}
    if(installs.length){
     notify('activity','Installed for the website: '+installs.map(i=>(i.ok?'':'FAILED ')+i.packages.join(', ')+' in '+i.directory).join('; ')+'.');
     runtimeNote+='\nPACKAGES INSTALLED BY THE DESKTOP: see artifacts/install-result.json ('+installs.map(i=>(i.ok?'ok ':'failed ')+i.directory).join(', ')+'). Use them; do not try to download packages yourself.';
    }
   }
   if(batch.some(t=>BROWSER_ROLES.has(t.agent))){
    status('running','Checking the website in a real browser (desktop step).');
    try{
     let report;
     try{report=await browserCheck({job,root});}catch(error){
      if(!/not found on this PC/.test(error.message))throw error;
      notify('activity','Auto-fix: no web browser on this PC. Installing Google Chrome for website checks…');
      installBrowser();report=await browserCheck({job,root});
     }
     const errors=report.problems.filter(p=>p.severity==='error');
     notify('activity','Browser check ('+report.browser.name+'): '+(errors.length?errors.length+' problem(s) to fix, first: '+errors[0].page+' '+errors[0].message:'passed')+'. Evidence: artifacts/browser-check.md and artifacts/browser/.');
     runtimeNote+='\nREAL BROWSER EVIDENCE: Your sandbox has no browser, so the desktop runner (outside the sandbox) just opened the built site ('+report.site_dir+') in real '+report.browser.name+' '+(report.browser.version||'')+'. It saved desktop (1366px) and mobile (390px) screenshots in artifacts/browser/, layout/image/console checks, keyboard Tab and mobile menu checks, and the primary CTA click and destination check in artifacts/browser-check.json and artifacts/browser-check.md. Use these files as the rendered-browser evidence (for example in homepage-qa.json flow.desktop_evidence, flow.mobile_evidence and cta.evidence) and fix any problems they list. A missing browser in your own sandbox is never a reason to fail: do not search for browsers or install Playwright/Puppeteer. If you change the site after this check, you may re-run node lib/browser-check.mjs --job <job>; if that cannot start a browser in your sandbox, note in limitations that the desktop check predates your last edit and continue.';
    }catch(error){
     notify('activity','Browser check skipped: '+redact(error.message).slice(0,300));
     runtimeNote+='\nREAL BROWSER EVIDENCE: The desktop could not run a browser check ('+redact(error.message).slice(0,200)+'). Do the strongest static checks you can (HTML structure, CSS media queries, link targets, the CTA href), record that rendered checks were not possible on this PC in limitations, and continue. A missing browser is not a reason to fail the role.';
    }
   }
   const safety=' Your sandbox has no internet. If the website needs an npm package or tool, do not stop and do not fail the role for that alone: add it to the site package.json, or save artifacts/install-request.json as {"directory":"site","packages":["name@version"],"reason":"why"}, then end the session with workflow fail --reason "needs install: <packages>". The desktop installs it outside the sandbox and runs you again.'+' If running node fails inside your sandbox (for example EPERM or access denied), do not stop: finish the work, save the handoff file at its path, and end; the desktop runner verifies and completes saved handoffs for you. If blocked by a real problem, use workflow fail with a precise reason. Never edit state.json directly or create fake passing evidence. Read the brief authorization; do not deploy, publish, push hosted source, or change audience unless the current brief explicitly authorizes that action.\n';
   const prompt=batch.length===1
    ? agentPrompt(job,claimed,task.agent)+runtimeNote+'\n\nDESKTOP EXECUTION: The desktop runner has already claimed this role. Do not claim it again. You are the actual worker for ONLY this assigned role; do not spawn other workers or execute the next role. Perform real work, save evidence and the required handoff, then run the normal workflow complete command. The desktop starts the next separate worker only after this stage is done.'+safety
    : agentPrompt(job,claimed,task.agent)+runtimeNote+'\n\nFAST MODE, ONE SESSION, SEVERAL ROLES: The desktop runner has already claimed the first role ('+task.agent+'). In this session perform these roles in this exact order, one at a time:\n'+
      batch.map((t,i)=>(i+1)+'. '+t.agent+' (stage '+t.id+'): read '+(t.instruction_file||'agents/roles.md')+'; handoff '+t.artifact+'; required outputs: '+((t.required_outputs||[]).join(', ')||'substantive role output and evidence')).join('\n')+
      '\nFor each role: do its real work, save its handoff with its own stage_id and agent, then run node workflow.mjs complete --job "'+job+'" --agent <role>. Then claim the next role with node workflow.mjs claim --job "'+job+'" --agent <next role> and continue. Stop after the last role in this list; never start a role outside it and never spawn other workers. '+
      'Work efficiently: reuse what you already read in this session instead of re-reading files, do not repeat checks an earlier role already verified, use at most 3 web searches in research, prefer the bundled tools (node lib/seo-agent.mjs audit, node lib/voice-check.mjs) and fix only real failures.'+safety;
   let lastError='',buffer='',discarding=false;
   // Live progress inside a multi-step session: announce each step as it starts and finishes.
   const announced=new Set();
   const watch=batch.length>1?setInterval(()=>{try{
    for(const t of read(path.join(job,'state.json')).tasks.filter(x=>batchIds.includes(x.id))){
     if(t.status==='running'&&t.id!==ownedTask){ownedTask=t.id;activeAgent=t.agent;status('running','Working: '+t.agent);}
     if(t.status==='done'&&!announced.has(t.id)&&t.id!==task.id||t.status==='done'&&t.id===task.id&&!announced.has(t.id)){announced.add(t.id);notify('handoff',t.agent+' completed. Passing saved outputs to the next agent.');}
    }
   }catch{}},1000):null;
   const runEngine=effortLevel=>new Promise(resolve=>{
    lastError='';buffer='';discarding=false;
    try{child=launch(engine,engineArgs(root,effortLevel),{cwd:root,windowsHide:true,stdio:['pipe','pipe','pipe'],env:engineEnv()});}catch(error){resolve({code:1,error:error.message});return;}
    const line=text=>{if(!text.trim())return;try{const event=JSON.parse(text);if(event.type==='error'||event.type==='turn.failed'){lastError=logMessage(event.message||event.error?.message||'Engine reported a failure');notify('error',lastError);}else if(event.item?.type==='agent_message')notify('message',event.item.text||'');else if(event.item?.type==='command_execution')notify('command',String(event.item.command||'Command')+' ['+(event.item.status||event.type)+']');else if(event.type==='thread.started'||event.type==='turn.completed')notify('engine',event.type);else if(event.item?.type)notify('activity',event.item.type+' / '+event.type);}catch{notify('engine',text);}};
    child.stdout.setEncoding('utf8');
    child.stdout.on('data',data=>{
     let start=0;
     while(start<data.length){
      const newline=data.indexOf('\n',start);
      const end=newline===-1?data.length:newline;
      if(!discarding){
       if(buffer.length+end-start<=maxEngineLine)buffer+=data.slice(start,end);
       else{buffer='';discarding=true;notify('engine','Skipped an oversized engine output record.');}
      }
      if(newline===-1)break;
      if(!discarding)line(buffer);
      buffer='';discarding=false;start=newline+1;
     }
    });
    child.stderr.on('data',data=>notify('engine',data.toString().trim()));
    child.once('error',error=>resolve({code:1,error:error.message}));
    child.once('close',code=>{if(buffer)line(buffer);resolve({code,error:lastError});});
    child.stdin.on('error',()=>{});child.stdin.end(prompt);
   });
   let result=await runEngine(effort);child=null;
   if(result.code!==0&&effort&&!stop&&/reasoning|model_reasoning_effort|unsupported|invalid value|unknown variant/i.test(result.error||'')&&
      read(path.join(job,'state.json')).tasks.filter(t=>batchIds.includes(t.id)&&t.status==='done').length===0){
    notify('engine','This AI account does not accept the faster setting; continuing with the normal setting.');
    result=await runEngine(undefined);child=null;
   }
   if(result.code!==0&&!stop&&TRANSIENT_ENGINE.test(result.error||'')&&
      read(path.join(job,'state.json')).tasks.filter(t=>batchIds.includes(t.id)&&t.status==='done').length===0){
    notify('activity','Auto-fix: the AI service had a temporary problem ('+String(result.error).slice(0,120)+'). Waiting 30 seconds and trying again.');
    await new Promise(r=>setTimeout(r,process.env.AGENTIC_TEST_FAST_RETRY?10:30000));
    result=await runEngine(effort);child=null;
   }
   if(watch)clearInterval(watch);
   if(!stop&&fs.existsSync(path.join(job,'artifacts','install-request.json'))){
    try{const installs=install(job);notify('activity','Installed what the AI asked for: '+installs.map(i=>(i.ok?'':'FAILED ')+i.packages.join(', ')).join('; ')+'.');}catch(error){notify('activity','Install request failed: '+redact(error.message).slice(0,200));}
   }
   if(!stop){
    for(const t of batch){
     const now=read(path.join(job,'state.json')).tasks.find(x=>x.id===t.id);
     if(!now||now.status==='done')continue;
     if(now.status==='failed')break; // the agent stopped this step on purpose; never override that
     if(!fs.existsSync(path.join(job,t.artifact)))break;
     try{
      if(now.status==='pending')queue(root,job,['claim','--agent',t.agent]);
      queue(root,job,['complete','--agent',t.agent]);
      notify('activity','Auto-fix: the AI saved its '+t.agent+' handoff but could not record it in its sandbox; the desktop verified and completed it.');
     }catch(error){notify('activity','Auto-fix could not complete '+t.agent+': '+redact(error.message).slice(0,300));break;}
    }
   }
   const after=read(path.join(job,'state.json')).tasks;
   const running=after.find(t=>batchIds.includes(t.id)&&t.status==='running');
   if(running){ownedTask=running.id;activeAgent=running.agent;}
   if(stop){failOwned('Desktop worker stopped by the user. Partial work was preserved; inspect it before retrying.');status('stopped','Stopped. Review partial work, then retry the stage to continue.');return;}
   const completed=batch.filter(t=>after.find(x=>x.id===t.id)?.status==='done');
   const canRetry=()=>!stop&&!pause&&(autoRetries.get(task.id)||0)<MAX_AUTO_RETRIES;
   if(result.code!==0&&completed.length===0&&canRetry()){failOwned('Codex worker failed: '+redact(result.error||'Engine exited with code '+result.code));ownedTask=null;continue;}
   if((completed.length===0||running)&&canRetry()){failOwned('The engine ended without a verified completed handoff. Review the worker log and partial files.');ownedTask=null;continue;}
   if(result.code!==0&&completed.length===0){failOwned('Codex worker failed: '+redact(result.error||'Engine exited with code '+result.code));throw new Error(result.error||'Codex worker exited with code '+result.code);}
   if(completed.length===0||running){failOwned('The engine ended without a verified completed handoff. Review the worker log and partial files.');
    const current=after.find(t=>t.id===ownedTask);throw new Error(current?.failure||'The agent did not complete its validated handoff.');}
   for(const done of completed){
    try{validate(job,{...done,status:'done'});}catch(error){
     queue(root,job,['reopen','--stage',done.id,'--reason','Desktop independently rejected the agent handoff: '+redact(error.message)]);
     queue(root,job,['claim','--agent',done.agent]);ownedTask=done.id;activeAgent=done.agent;
     failOwned('Desktop validation failed: '+redact(error.message));throw error;
    }
    if(!announced.has(done.id)){announced.add(done.id);notify('handoff',done.agent+' completed. Passing saved outputs to the next agent.');}
   }
   ownedTask=null;
  }
 }catch(error){try{if(ownedTask)failOwned(redact(error.message));}catch{}status('blocked',error.message);throw error;}
 finally{clearInterval(poll);control?.off('command',onControl);try{if(fs.existsSync(controlFile)&&read(controlFile).nonce===release.owner.nonce)fs.unlinkSync(controlFile);}catch{}release();}
}
