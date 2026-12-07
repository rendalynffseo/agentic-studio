import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {EventEmitter} from 'node:events';
import {PassThrough} from 'node:stream';
import {spawnSync} from 'node:child_process';
import {pathToFileURL} from 'node:url';
import {runWorker,acquireLock,engineArgs,redact,workspace,controlWorker,recoverWorker,draftHomepage,draftFaq,openWebsitePreview,engineEnv,TECHNICAL_FAILURE} from './lib/desktop-worker.mjs';

function fixture(){
 const root=fs.mkdtempSync(path.join(os.tmpdir(),'desktop-worker-')),job=path.join(root,'jobs','test');fs.mkdirSync(path.join(root,'desktop'),{recursive:true});
 const brief=path.join(root,'brief.json');fs.writeFileSync(brief,JSON.stringify({project_name:'Worker fixture',request:'A neutral test of role handoffs',workflow_team:'classic'}));
 const result=spawnSync(process.execPath,[path.join(workspace,'workflow.mjs'),'init','--brief',brief,'--job',job],{encoding:'utf8'});assert.equal(result.status,0,result.stderr);
 fs.writeFileSync(path.join(root,'workflow.mjs'),`import {run} from ${JSON.stringify(pathToFileURL(path.join(workspace,'workflow.mjs')).href)};try{run(process.argv.slice(2));}catch(e){console.error(e.message);process.exitCode=1;}`);
 const state=JSON.parse(fs.readFileSync(path.join(job,'state.json'),'utf8'));state.tasks=state.tasks.slice(0,2);fs.writeFileSync(path.join(job,'state.json'),JSON.stringify(state));
 return {root,job,state:()=>JSON.parse(fs.readFileSync(path.join(job,'state.json'),'utf8')),cleanup:()=>fs.rmSync(root,{recursive:true,force:true})};
}
function fakeEngine(fixture,{complete=true,forge=false,saveOnly=false,onStarted}={}){
 return (engine,args)=>{
  assert.ok(args.includes('workspace-write'));assert.ok(!args.some(a=>a.includes('dangerously')));
  const child=new EventEmitter();child.stdout=new PassThrough();child.stderr=new PassThrough();child.stdin=new PassThrough();let prompt='';child.stdin.on('data',data=>prompt+=data);
  child.stdin.on('finish',()=>setImmediate(()=>{
   const task=fixture.state().tasks.find(t=>t.status==='running');assert.ok(task,'Desktop claims the assigned role before launch');assert.ok(prompt.includes(task.agent));assert.ok(prompt.includes('already claimed'));
   onStarted?.(child);
   if(complete){const evidence='artifacts/'+task.id+'-actual-output.md';fs.writeFileSync(path.join(fixture.job,evidence),'Output created by the simulated engine process.');fs.writeFileSync(path.join(fixture.job,task.artifact),JSON.stringify({stage_id:task.id,agent:task.agent,summary:'Fixture work',handoff:'Next queued role',decisions:[],assumptions:[],sources:[],outputs:[evidence],checks:[{name:'Fixture output',passed:true,evidence}],limitations:[]}));
    const result=saveOnly?{status:0}:spawnSync(process.execPath,[path.join(fixture.root,'workflow.mjs'),'complete','--job',fixture.job,'--agent',task.agent],{encoding:'utf8'});assert.equal(result.status,0,result.stderr);
    if(forge)fs.unlinkSync(path.join(fixture.job,evidence));
   }
   child.stdout.write(JSON.stringify({type:'item.completed',item:{type:'agent_message',text:'Role done'}})+'\n');child.emit('close',0);
  }));return child;
 };
}

test('desktop starts separate role processes and advances only verified completed tasks',async()=>{
 const f=fixture(),events=[];let calls=0;try{await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),launch:fakeEngine(f,{onStarted:()=>calls++})});assert.equal(calls,2);assert.ok(f.state().tasks.every(t=>t.status==='done'));assert.equal(events.at(-1).status,'complete');assert.ok(!fs.existsSync(path.join(f.root,'desktop/worker-runtime.lock')));}finally{f.cleanup();}
});
test('homepage drafts use the read-only engine and reject overlong responses',async()=>{
 const f=fixture();
 try {
  const engine=path.join(f.root,'fake-engine.exe');
  fs.writeFileSync(engine,'fixture');
  fs.writeFileSync(path.join(f.root,'desktop','worker-settings.json'),JSON.stringify({engine_path:engine}));
  let draft={seo:{query:'Example topic',intent:'Understand the example',title:'Example page',description:'Read the example.'},
   sections:[{heading:'First section',paragraphs:['Useful copy']}]};
  let expectedModel='';
  const launch=(binary,args,options,done)=>{
   assert.equal(binary,engine);
   assert.equal(args[args.indexOf('--sandbox')+1],'read-only');
   assert.ok(!args.includes('--search'));
   if(expectedModel)assert.equal(args[args.indexOf('--model')+1],expectedModel);
   else assert.ok(!args.includes('--model'));
   const stdin=new PassThrough();
   let prompt='';
   stdin.on('data',buffer=>prompt+=buffer.toString());
   stdin.on('finish',()=>{
    assert.match(prompt,/existing paragraph/);
    assert.match(prompt,/descriptive H2 headings/);
    assert.match(prompt,/"query":"Example topic"/);
    done(null,JSON.stringify({type:'item.completed',item:{type:'agent_message',text:JSON.stringify(draft)}}));
   });
   return {stdin};
  };
  const request={site:'Test',content:'An existing paragraph',guidance:'Expand the offer',maxWords:4,query:'Example topic'};
  assert.deepEqual(await draftHomepage(request,f.root,launch),draft);
  await assert.rejects(draftHomepage({...request,maxWords:3},f.root,launch),/word limit/);
  await assert.rejects(draftHomepage({...request,minWords:2000,maxWords:5000},f.root,launch),/too short/);
  expectedModel='organization/example-model';
  assert.deepEqual(await draftHomepage({...request,model:expectedModel},f.root,launch),draft);
  await assert.rejects(draftHomepage({...request,model:'--override'},f.root,launch),/valid model ID/);
  draft={...draft,sections:[{heading:'Detailed guide',paragraphs:Array(5).fill(('word '.repeat(900)).trim())}]};
  assert.deepEqual(await draftHomepage({...request,model:expectedModel,minWords:4000,maxWords:5000},f.root,launch),draft);
  // Keywords to include: reported per keyword, plus human-voice findings on the draft.
  const checked=await draftHomepage({...request,model:expectedModel,minWords:4000,maxWords:5000,keywords:['word word','missing phrase']},f.root,launch);
  assert.deepEqual(checked.sections,draft.sections);
  assert.deepEqual(checked.checks.keywords.map(k=>[k.keyword,k.count>0]),[['Example topic',false],['word word',true],['missing phrase',false]]);
  assert.equal(typeof checked.checks.voice.passed,'boolean');
  await assert.rejects(draftHomepage({...request,keywords:Array(16).fill('x')},f.root,launch),/15 keywords/);
  // Blog posts: rewrite or add sections; rewrite is only for posts.
  const rewritten=await draftHomepage({...request,model:expectedModel,minWords:4000,maxWords:5000,keywords:[],kind:'post',mode:'rewrite'},f.root,launch);
  assert.deepEqual(rewritten.sections,draft.sections);
  await assert.rejects(draftHomepage({...request,kind:'homepage',mode:'rewrite'},f.root,launch),/rewrite a blog post/);
  await assert.rejects(draftHomepage({...request,kind:'page'},f.root,launch),/rewrite a blog post/);
 } finally { f.cleanup(); }
});

test('DeepSeek and Gemini use their own APIs and keep keys out of the draft prompt',async()=>{
 const draft={seo:{query:'Guide',intent:'Find a guide',title:'Quick guide',description:'Review the guide.'},
  sections:[{heading:'Quick guide',paragraphs:['Review details.'],link:{label:'Read more',destination:'/guide/'}}]};
 const request={site:'Example',content:'Current copy',guidance:'',maxWords:10,apiKey:'test-provider-key',relatedPages:['/guide/']};
 const noCodex=()=>assert.fail('External providers must not launch Codex');
 for(const provider of ['deepseek','gemini']){
  const model=provider==='deepseek'?'deepseek-v4-pro':'gemini-3.8-flash';
  const send=async(url,options)=>{
   assert.equal(options.redirect,'error');
   assert.ok(!url.includes(request.apiKey)&&!options.body.includes(request.apiKey));
   if(provider==='deepseek'){
    assert.equal(url,'https://api.deepseek.com/chat/completions');
    assert.equal(options.headers.Authorization,'Bearer '+request.apiKey);
    assert.equal(JSON.parse(options.body).model,model);
    return Response.json({choices:[{message:{content:JSON.stringify(draft)}}]});
   }
   assert.equal(url,'https://generativelanguage.googleapis.com/v1beta/models/'+model+':generateContent');
   assert.equal(options.headers['x-goog-api-key'],request.apiKey);
   assert.equal(JSON.parse(options.body).generationConfig.responseMimeType,'application/json');
   return Response.json({candidates:[{content:{parts:[{thought:true,text:'ignore'},{text:JSON.stringify(draft)}]}}]});
  };
  assert.deepEqual(await draftHomepage({...request,provider,model},workspace,noCodex,send),draft);
  const withoutUnknownLink=await draftHomepage({...request,provider,model,relatedPages:[]},workspace,noCodex,send);
  assert.equal(withoutUnknownLink.sections[0].link,undefined);
  await assert.rejects(draftHomepage({...request,provider,model},workspace,noCodex,
   async()=>new Response(request.apiKey,{status:401})),error=>error.message.includes('Check the API key')&&!error.message.includes(request.apiKey));
 }
});

test('website preview serves the unsaved page and local assets without opening other workspace files',async()=>{
 const f=fixture(),folder=path.join(f.root,'sites','example-manual');
 fs.mkdirSync(path.join(folder,'guide'),{recursive:true});
 fs.writeFileSync(path.join(folder,'guide','index.html'),'<p>Saved page</p>');
 fs.writeFileSync(path.join(folder,'style.css'),'body{color:black}');
 fs.writeFileSync(path.join(folder,'.env.local'),'private fixture');
 let preview;
 try {
  preview=await openWebsitePreview(folder,'guide\\index.html','<p>Unsaved edit</p>',f.root);
  const initial=await fetch(preview.url);
  assert.equal(await initial.text(),'<p>Unsaved edit</p>');
  const cookie=initial.headers.get('set-cookie').split(';')[0];
  const origin=new URL(preview.url).origin;
  assert.equal((await fetch(origin+'/style.css')).status,403);
  const headers={cookie};
  assert.equal(await (await fetch(origin+'/style.css',{headers})).text(),'body{color:black}');
  assert.equal(await (await fetch(origin+'/guide/',{headers})).text(),'<p>Unsaved edit</p>');
  assert.equal((await fetch(origin+'/.env.local',{headers})).status,404);
  assert.equal(fs.readFileSync(path.join(folder,'guide','index.html'),'utf8'),'<p>Saved page</p>');
 } finally {
  if(preview){preview.server.close();preview.server.closeAllConnections();}
  f.cleanup();
 }
});

test('a successful engine exit without evidence never completes a role',async()=>{
 const f=fixture();try{await assert.rejects(runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,launch:fakeEngine(f,{complete:false})}),/validated handoff/);assert.equal(f.state().tasks[0].status,'failed');assert.equal(f.state().tasks[1].status,'pending');}finally{f.cleanup();}
});
test('worker skips oversized engine records across chunks and keeps reading subsequent output',async()=>{
 const f=fixture(),events=[];
 try{
  await assert.rejects(runWorker({
   root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:event=>events.push(event),
   launch:fakeEngine(f,{complete:false,onStarted:child=>{
    child.stdout.write('a'.repeat(700000));
    child.stdout.write('b'.repeat(700000));
    child.stdout.write('discarded suffix\n');
    child.stdout.write(JSON.stringify({item:{type:'agent_message',text:'z'.repeat(20000)}})+'\n');
   }})
  }),/validated handoff/);
  assert.equal(events.filter(event=>event.message.includes('oversized engine output')).length,3); // first try + 2 automatic retries
  assert.ok(!events.some(event=>event.message.includes('discarded suffix')));
  assert.ok(events.some(event=>event.message.endsWith(' [truncated]')&&event.message.length<8300));
  assert.ok(events.some(event=>event.message==='Role done'));
 }finally{f.cleanup();}
});
test('desktop independently rejects a completed role whose evidence was removed',async()=>{
 const f=fixture();try{await assert.rejects(runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,launch:fakeEngine(f,{forge:true})}));assert.equal(f.state().tasks[0].status,'failed');assert.equal(f.state().tasks[1].status,'pending');}finally{f.cleanup();}
});
test('pause waits for the active role and does not launch the next worker',async()=>{
 const f=fixture(),control=new EventEmitter();let calls=0;try{await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,control,launch:fakeEngine(f,{onStarted:()=>{calls++;control.emit('command','pause');}})});assert.equal(calls,1);assert.equal(f.state().tasks[0].status,'done');assert.equal(f.state().tasks[1].status,'pending');assert.equal(JSON.parse(fs.readFileSync(path.join(f.job,'worker-status.json'),'utf8')).status,'paused');}finally{f.cleanup();}
});
test('stop preserves partial work and leaves the role failed, not completed',async()=>{
 const f=fixture(),control=new EventEmitter();try{await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,control,launch:fakeEngine(f,{complete:false,onStarted:()=>{fs.writeFileSync(path.join(f.job,'artifacts/partial.md'),'Partial work');control.emit('command','stop');}})});assert.equal(f.state().tasks[0].status,'failed');assert.ok(fs.existsSync(path.join(f.job,'artifacts/partial.md')));assert.equal(f.state().tasks[1].status,'pending');}finally{f.cleanup();}
});
test('global lock prevents duplicate workers and active external tasks are not taken over',async()=>{
 const f=fixture();try{const release=acquireLock(f.root,f.job);assert.throws(()=>acquireLock(f.root,f.job),/already running/);release();const state=f.state();state.tasks[0].status='running';fs.writeFileSync(path.join(f.job,'state.json'),JSON.stringify(state));await assert.rejects(runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,launch:()=>{throw new Error('Must not launch');}}),/already marked running/);assert.equal(f.state().tasks[0].status,'running');assert.ok(!fs.existsSync(path.join(f.root,'desktop/worker-runtime.lock')));}finally{f.cleanup();}
});
test('worker keeps normal sandbox settings and masks credential-shaped log values',()=>{
 assert.ok(engineArgs(workspace).includes('--search'));assert.ok(!engineArgs(workspace).some(a=>a.includes('dangerously')));
 const secret='sk-proj-'+ 'A'.repeat(32);assert.ok(!redact('Authorization: Bearer '+secret+' key='+secret).includes(secret));
});
test('another desktop window addresses controls to the current lock owner',()=>{
 const f=fixture();try{const release=acquireLock(f.root,f.job);controlWorker(f.root,f.job,'pause');const request=JSON.parse(fs.readFileSync(path.join(f.job,'worker-control.json'),'utf8'));assert.equal(request.nonce,release.owner.nonce);assert.equal(request.command,'pause');assert.throws(()=>controlWorker(f.root,f.job,'unknown'));release();}finally{f.cleanup();}
});
test('recovery refuses a live owner and marks interrupted work for review without losing files',()=>{
 const f=fixture();try{const state=f.state();state.tasks[0].status='running';fs.writeFileSync(path.join(f.job,'state.json'),JSON.stringify(state));fs.writeFileSync(path.join(f.job,'artifacts/partial.md'),'Keep this');const release=acquireLock(f.root,f.job);assert.throws(()=>recoverWorker(f.root,f.job),/already running/);release();recoverWorker(f.root,f.job);assert.equal(f.state().tasks[0].status,'failed');assert.ok(fs.existsSync(path.join(f.job,'artifacts/partial.md')));assert.equal(f.state().tasks[1].status,'pending');}finally{f.cleanup();}
});

test('FAQ drafts: at least 10 grounded questions, cleaned, deduplicated',async()=>{
 const faqs=Array.from({length:12},(_,i)=>({question:'Question number '+i+' about signup',answer:'A clear answer number '+i+' taken from the page content.'}));
 faqs.push({question:'Question number 1 about signup?',answer:'Duplicate question should be dropped by the cleaner.'});
 faqs.push({question:'Too short?',answer:'x'});
 let prompt='';
 const send=async(url,options)=>{prompt=JSON.parse(options.body).messages[0].content;return Response.json({choices:[{message:{content:JSON.stringify({faqs})}}]});};
 const noCodex=()=>assert.fail('must not launch Codex');
 const result=await draftFaq({site:'Example',content:'Page content about signup.',count:10,provider:'deepseek',model:'deepseek-v4-pro',apiKey:'k',existing:['Question number 0 about signup?']},workspace,noCodex,send);
 assert.equal(result.faqs.length,11,'existing and duplicate questions are removed');
 assert.ok(result.faqs.every(f=>f.question.endsWith('?')));
 assert.match(prompt,/only with facts stated in content/);
 await assert.rejects(draftFaq({content:'x',count:10,provider:'deepseek',model:'m',apiKey:'k'},workspace,noCodex,async()=>Response.json({choices:[{message:{content:JSON.stringify({faqs:faqs.slice(0,5)})}}]})),/at least 10/);
 await assert.rejects(draftFaq({content:'x',count:5,provider:'deepseek',model:'m',apiKey:'k'},workspace,noCodex,send),/invalid/);
});

test('fast mode runs a whole phase in one engine session, still validating every step',async()=>{
 const f=fixture(),events=[];let sessions=0,efforts=[];
 try{
  const brief=JSON.parse(fs.readFileSync(path.join(f.job,'brief.json'),'utf8'));brief.workflow_speed='fast';fs.writeFileSync(path.join(f.job,'brief.json'),JSON.stringify(brief));
  const launch=(engine,args)=>{
   sessions++;efforts.push(args.find(a=>a.startsWith('model_reasoning_effort'))??null);assert.ok(args.some(a=>a.startsWith('shell_environment_policy.set.NODE_OPTIONS')));
   const child=new EventEmitter();child.stdout=new PassThrough();child.stderr=new PassThrough();child.stdin=new PassThrough();let prompt='';child.stdin.on('data',d=>prompt+=d);
   child.stdin.on('finish',()=>setImmediate(()=>{
    assert.match(prompt,/FAST MODE, ONE SESSION, SEVERAL ROLES/);
    for(const [n,task] of f.state().tasks.entries()){
     if(task.status==='done')continue;
     if(task.status==='pending')assert.equal(spawnSync(process.execPath,[path.join(f.root,'workflow.mjs'),'claim','--job',f.job,'--agent',task.agent],{encoding:'utf8'}).status,0);
     const evidence='artifacts/'+task.id+'-out.md';fs.writeFileSync(path.join(f.job,evidence),'Output created by the simulated engine process, step '+n+'.');
     fs.writeFileSync(path.join(f.job,task.artifact),JSON.stringify({stage_id:task.id,agent:task.agent,summary:'Fixture work',handoff:'Next',decisions:[],assumptions:[],sources:[],outputs:[evidence],checks:[{name:'Fixture',passed:true,evidence}],limitations:[]}));
     assert.equal(spawnSync(process.execPath,[path.join(f.root,'workflow.mjs'),'complete','--job',f.job,'--agent',task.agent],{encoding:'utf8'}).status,0);
    }
    child.stdout.write(JSON.stringify({type:'item.completed',item:{type:'agent_message',text:'Phase done'}})+'\n');child.emit('close',0);
   }));return child;
  };
  await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),launch});
  assert.equal(sessions,1,'queue + planning (both Plan phase) ran in one session');
  assert.deepEqual(efforts,['model_reasoning_effort="low"']);
  assert.ok(f.state().tasks.every(t=>t.status==='done'));
  assert.equal(events.filter(e=>e.type==='handoff').length,2,'each step is reported once');
 }finally{f.cleanup();}
});

test('per-website locks allow up to 3 workers at once',async()=>{
 const {activeWorkers,MAX_WORKERS,lockFile}=await import('./lib/desktop-worker.mjs');
 const f=fixture();
 try{
  const jobs=[1,2,3].map(n=>{const dir=path.join(f.root,'jobs','other'+n);fs.mkdirSync(dir,{recursive:true});return dir;});
  const releases=[acquireLock(f.root,jobs[0]),acquireLock(f.root,jobs[1])];
  assert.equal(activeWorkers(f.root,f.job),2);
  const third=acquireLock(f.root,f.job);
  assert.equal(MAX_WORKERS,3);
  assert.throws(()=>acquireLock(f.root,jobs[2]),/Up to 3 websites/);
  third();releases.forEach(r=>r());
  assert.ok(!fs.existsSync(lockFile(f.job)));
 }finally{f.cleanup();}
});

test('auto-fix: the desktop completes a handoff the AI saved but could not record (sandbox EPERM)',async()=>{
 const f=fixture(),events=[];let launched=0;
 try{
  const inner=fakeEngine(f,{saveOnly:true});
  await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),launch:(e,a,o)=>{launched++;assert.match(o.env.NODE_OPTIONS,/--preserve-symlinks/);return inner(e,a,o);}});
  assert.equal(launched,2);assert.ok(f.state().tasks.every(t=>t.status==='done'));
  assert.ok(events.some(e=>/Auto-fix: the AI saved its/.test(e.message)));
 }finally{f.cleanup();}
});
test('auto-fix: a technical failure is retried automatically, then the work continues',async()=>{
 const f=fixture(),events=[];let calls=0;
 try{
  const ok=fakeEngine(f),broken=fakeEngine(f,{complete:false});
  await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),launch:(...x)=>(++calls===1?broken:ok)(...x)});
  assert.equal(calls,3);assert.ok(f.state().tasks.every(t=>t.status==='done'));
  assert.ok(events.some(e=>/Trying again automatically [(]1 of 2[)]/.test(e.message)));
 }finally{f.cleanup();}
});
test('auto-fix: a step left running by a crashed worker of ours is reset; NODE_OPTIONS keeps existing flags',async()=>{
 assert.equal(engineEnv({NODE_OPTIONS:'--max-old-space-size=4096'}).NODE_OPTIONS,'--max-old-space-size=4096 --preserve-symlinks --preserve-symlinks-main');
 assert.equal(engineEnv({NODE_OPTIONS:'--preserve-symlinks'}).NODE_OPTIONS,'--preserve-symlinks --preserve-symlinks-main');
 assert.ok(TECHNICAL_FAILURE.test("EPERM: operation not permitted, lstat 'C:\Users\ASUS'"));
 assert.ok(!TECHNICAL_FAILURE.test('The brief has no domain; ask the owner which domain to use.'));
 const f=fixture();
 try{
  const state=f.state();state.tasks[0].status='running';state.tasks[0].attempts=1;fs.writeFileSync(path.join(f.job,'state.json'),JSON.stringify(state));
  const dead=spawnSync(process.execPath,['-e','0']).pid;
  fs.writeFileSync(path.join(f.job,'worker-status.json'),JSON.stringify({status:'running',pid:dead,agent:state.tasks[0].agent}));
  await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,launch:fakeEngine(f)});
  assert.ok(f.state().tasks.every(t=>t.status==='done'));
 }finally{f.cleanup();}
});

test('auto-fix: QA blocked by "no browser" is retried with real browser evidence from the desktop',async()=>{
 const f=fixture(),events=[];let prompt='',checks=0;
 try{
  const brief=JSON.parse(fs.readFileSync(path.join(f.job,'brief.json'),'utf8'));brief.homepage_scope='preserve';brief.writing_voice='standard';fs.writeFileSync(path.join(f.job,'brief.json'),JSON.stringify(brief));
  const state=f.state();state.tasks[0].agent='qa-agent';state.tasks[0].status='failed';state.tasks[0].attempts=1;
  state.tasks[0].failure='Required rendered homepage desktop/mobile inspection remain unverified. Confirmed no browser binary or Playwright/Puppeteer package is installed.';
  fs.writeFileSync(path.join(f.job,'state.json'),JSON.stringify(state));
  const inner=fakeEngine(f);
  const browserCheck=async()=>{checks++;return {site_dir:'site',browser:{name:'Microsoft Edge',version:'1'},problems:[]};};
  await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),browserCheck,launch:(...a)=>{const child=inner(...a);child.stdin.on('data',d=>prompt+=d);return child;}});
  assert.ok(checks>=1,'the desktop ran the browser check before QA');
  assert.match(prompt,/REAL BROWSER EVIDENCE/);assert.match(prompt,/never a reason to fail/);
  assert.ok(f.state().tasks.every(t=>t.status==='done'));
  assert.ok(events.some(e=>/had no browser in its sandbox/.test(e.message)));
 }finally{f.cleanup();}
});
test('auto-fix never completes a step the agent failed on purpose',async()=>{
 const f=fixture(),events=[];
 try{
  const launch=(engine,args)=>{
   const child=new EventEmitter();child.stdout=new PassThrough();child.stderr=new PassThrough();child.stdin=new PassThrough();
   child.stdin.on('finish',()=>setImmediate(()=>{
    const task=f.state().tasks.find(t=>t.status==='running');
    fs.writeFileSync(path.join(f.job,task.artifact),JSON.stringify({stage_id:task.id,agent:task.agent,summary:'x',handoff:'x',decisions:[],assumptions:[],sources:[],outputs:[],checks:[],limitations:[]}));
    spawnSync(process.execPath,[path.join(f.root,'workflow.mjs'),'fail','--job',f.job,'--agent',task.agent,'--reason','The brief has no domain; ask the owner which domain to use.'],{encoding:'utf8'});
    child.emit('close',0);
   }));return child;
  };
  await assert.rejects(runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),launch}),/no domain/);
  assert.equal(f.state().tasks[0].status,'failed');
  assert.ok(!events.some(e=>/Auto-fix could not complete|desktop verified and completed/.test(e.message)));
 }finally{f.cleanup();}
});
test('auto-fix: a step that needs a package gets it installed by the desktop and runs again',async()=>{
 const f=fixture(),events=[];let calls=0,installs=0;
 try{
  const ok=fakeEngine(f);
  const needsInstall=(engine,args)=>{
   const child=new EventEmitter();child.stdout=new PassThrough();child.stderr=new PassThrough();child.stdin=new PassThrough();
   child.stdin.on('finish',()=>setImmediate(()=>{
    const task=f.state().tasks.find(t=>t.status==='running');
    fs.writeFileSync(path.join(f.job,'artifacts','install-request.json'),JSON.stringify({directory:'site',packages:['vite@5']}));
    spawnSync(process.execPath,[path.join(f.root,'workflow.mjs'),'fail','--job',f.job,'--agent',task.agent,'--reason','needs install: vite@5'],{encoding:'utf8'});
    child.emit('close',0);
   }));return child;
  };
  const install=job=>{if(fs.existsSync(path.join(job,'artifacts','install-request.json'))){installs++;fs.rmSync(path.join(job,'artifacts','install-request.json'));return [{ok:true,directory:'site',packages:['vite@5'],output:''}];}return [];};
  await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),install,launch:(...a)=>(++calls===1?needsInstall:ok)(...a)});
  assert.equal(installs,1);assert.ok(f.state().tasks.every(t=>t.status==='done'));
  assert.ok(events.some(e=>/Installed what the AI asked for/.test(e.message)));
 }finally{f.cleanup();}
});

test('parallel: writing, blog posts and design run at the same time; development waits for all three',async()=>{
 const f=fixture(),events=[];let live=0,peak=0;const order=[];
 try{
  const state=f.state(),base=state.tasks[0];
  state.tasks=['content-agent','blog-writing-agent','design-agent','development-agent'].map((agent,i)=>({...base,id:'p'+i,agent,title:agent,status:'pending',attempts:0,artifact:'artifacts/handoff-p'+i+'.json'}));
  fs.writeFileSync(path.join(f.job,'state.json'),JSON.stringify(state));
  const launch=(engine,args)=>{
   const child=new EventEmitter();child.stdout=new PassThrough();child.stderr=new PassThrough();child.stdin=new PassThrough();let prompt='';child.stdin.on('data',d=>prompt+=d);
   child.stdin.on('finish',()=>{
    live++;peak=Math.max(peak,live);
    const agent=(prompt.match(/worker for ONLY ([a-z-]+-agent)/)||prompt.match(/You are the actual worker for ONLY this assigned role/)&&[null,f.state().tasks.find(t=>t.status==='running').agent])[1];
    const task=f.state().tasks.find(t=>t.agent===agent);
    assert.equal(task.status,'running','the desktop claimed '+agent+' before starting it');
    order.push('start '+agent);
    setTimeout(()=>{
     const evidence='artifacts/'+task.id+'-out.md';fs.writeFileSync(path.join(f.job,evidence),'Output from '+agent);
     fs.writeFileSync(path.join(f.job,task.artifact),JSON.stringify({stage_id:task.id,agent,summary:'Fixture work',handoff:'Next',decisions:[],assumptions:[],sources:[],outputs:[evidence],checks:[{name:'Fixture',passed:true,evidence}],limitations:[]}));
     const done=spawnSync(process.execPath,[path.join(f.root,'workflow.mjs'),'complete','--job',f.job,'--agent',agent],{encoding:'utf8'});assert.equal(done.status,0,done.stderr);
     order.push('done '+agent);live--;child.emit('close',0);
    },150);
   });return child;
  };
  await runWorker({root:f.root,job:f.job,engine:'mock',checkLogin:false,emit:e=>events.push(e),launch});
  assert.equal(peak,3,'content, blog writing and design ran at the same time');
  assert.ok(order.indexOf('start development-agent')>Math.max(...['content-agent','blog-writing-agent','design-agent'].map(a=>order.indexOf('done '+a))),'development started after all three finished');
  assert.ok(f.state().tasks.every(t=>t.status==='done'));
  assert.ok(events.some(e=>/Parallel: content, blog-writing, design/.test(e.message)));
  assert.equal(events.filter(e=>e.type==='handoff').length,4);
  assert.ok(!fs.existsSync(path.join(f.job,'state.lock')),'the state lock is released');
 }finally{f.cleanup();}
});

test('parallel: one step failing does not lose the others, and retry picks the failed one',async()=>{
 const f=fixture();
 try{
  const state=f.state(),base=state.tasks[0];
  state.tasks=['content-agent','blog-writing-agent','design-agent','development-agent'].map((agent,i)=>({...base,id:'p'+i,agent,title:agent,status:'pending',attempts:0,artifact:'artifacts/handoff-p'+i+'.json'}));
  fs.writeFileSync(path.join(f.job,'state.json'),JSON.stringify(state));
  const wf=(...a)=>spawnSync(process.execPath,[path.join(f.root,'workflow.mjs'),...a,'--job',f.job],{encoding:'utf8'});
  for(const a of ['content-agent','blog-writing-agent','design-agent'])assert.equal(wf('claim','--agent',a).status,0);
  assert.match(wf('claim','--agent','development-agent').stderr,/Next task belongs to/,'development cannot start early');
  assert.equal(wf('fail','--agent','blog-writing-agent','--reason','needs input').status,0);
  assert.equal(wf('retry').status,0);
  const now=f.state().tasks;
  assert.deepEqual(now.map(t=>t.status),['running','pending','running','pending']);
 }finally{f.cleanup();}
});

test('parallel: design still runs with the writers when affiliate links sit between them; affiliate runs next',async()=>{
 const {availableTasks}=await import('./lib/agent-team.mjs');
 const task=(agent,status='pending')=>({agent,status});
 let tasks=[task('architecture-agent','done'),task('content-agent'),task('blog-writing-agent'),task('affiliate-agent'),task('design-agent'),task('development-agent')];
 assert.deepEqual(availableTasks(tasks).map(t=>t.agent),['content-agent','blog-writing-agent','design-agent']);
 tasks=tasks.map(t=>['content-agent','blog-writing-agent','design-agent'].includes(t.agent)?{...t,status:'done'}:t);
 assert.deepEqual(availableTasks(tasks).map(t=>t.agent),['affiliate-agent'],'affiliate waits for the copy and blog posts, then runs alone');
 tasks=[task('content-agent','done'),task('design-agent'),task('development-agent')];
 assert.deepEqual(availableTasks(tasks).map(t=>t.agent),['design-agent'],'development never joins the group');
 assert.deepEqual(availableTasks([task('qa-agent'),task('release-agent')]).map(t=>t.agent),['qa-agent'],'other steps stay one at a time');
});
