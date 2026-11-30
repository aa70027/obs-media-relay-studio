const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const source=fs.readFileSync(process.argv[2],'utf8');
const message='اجازه میخواهیم که شروع پخش زنده را همیشه به شما اطلاع رسانی کنیم .';
class Element {
  constructor(tag){this.tag=tag;this.children=[];this.events={};this.hidden=true;this.dataset={};this.textContent='';}
  append(...nodes){this.children.push(...nodes);}
  setAttribute(key,value){this[key]=value;}
  addEventListener(event,callback){this.events[event]=callback;}
  querySelector(tag){return this.children.find(node=>node.tag===tag) || this.children.map(node=>node.querySelector?.(tag)).find(Boolean);}
  showModal(){this.open=true;}close(){this.open=false;}remove(){this.removed=true;}focus(){}
}
async function boot(options={}) {
  const timers=[],events={},added=[],installed=[new Element('button')],open=[new Element('a')],push=[new Element('button')];
  let permissionCalls=0,registrations=0,subscriptions=0,posted=0,redirect='';
  const notification={permission:options.permission || 'default',requestPermission:async()=>{permissionCalls++;notification.permission='granted';return 'granted';}};
  const sub={toJSON:()=>({endpoint:'https://fcm.googleapis.com/fcm/send/fixture',keys:{}}),unsubscribe:async()=>true};
  const reg={pushManager:{getSubscription:async()=>null,subscribe:async()=>{subscriptions++;return sub;}}};
  const memory=new Map(),storage={getItem:key=>memory.get(key),setItem:(key,value)=>memory.set(key,value)};
  const doc={body:{dataset:options.pwa?{pwaEntry:'true'}:{},append:node=>added.push(node)},head:{append:()=>{}},
    querySelector:()=>({}),querySelectorAll:selector=>selector==='[data-app-install]'?installed:selector==='[data-app-open]'?open:selector==='[data-push-button]'?push:[],
    createElement:tag=>new Element(tag),getElementById:id=>added.find(node=>node.id===id)};
  const context={document:doc,navigator:{userAgent:options.ios?'iPhone Safari':'Chrome/140.0',platform:options.ios?'iPhone':'Win32',maxTouchPoints:options.ios?1:0,
      serviceWorker:{register:async()=>{registrations++;return reg;},ready:Promise.resolve(reg)},
      getInstalledRelatedApps:async()=>options.installed?[{platform:'webapp',id:'https://www.zrmm.ir/'}]:[]},
    location:{origin:'https://www.zrmm.ir',pathname:options.pwa?'/pwa/':'/',search:'',hash:'',replace:url=>redirect=url},
    Notification:notification,PushManager:function(){},isSecureContext:true,
    matchMedia:query=>({matches:!!options.standalone && query.includes('standalone'),addEventListener:()=>{}}),
    sessionStorage:storage,localStorage:storage,URL,Uint8Array,Promise,
    atob:value=>Buffer.from(value,'base64').toString('binary'),
    setTimeout:(fn,delay)=>{timers.push({fn,delay});return timers.length;},clearTimeout:()=>{},
    fetch:async(url,settings)=>{if(settings?.method==='POST')posted++;return {ok:true,status:200,json:async()=>({enabled:false,public_key:Buffer.alloc(65,1).toString('base64url'),csrf:'token'})};}};
  context.window={Notification:notification,PushManager:context.PushManager,addEventListener:(name,callback)=>events[name]=callback};
  vm.runInNewContext(source,context);await new Promise(resolve=>setImmediate(resolve));
  return {timers,events,added,installed,open,push,context,stats:()=>({permissionCalls,registrations,subscriptions,posted,redirect})};
}
(async()=>{
  let app=await boot({installed:true});assert(app.installed[0].hidden);assert(!app.open[0].hidden);
  assert.equal(app.open[0].target,'_blank');assert.equal(app.open[0].rel,'noopener');
  assert.equal(app.stats().permissionCalls,0);
  app=await boot({pwa:true});assert(app.installed[0].hidden && app.open[0].hidden);
  app=await boot({standalone:true});assert.equal(app.stats().redirect,'/pwa/');assert.equal(app.stats().registrations,0);
  app=await boot();app.timers.find(timer=>timer.delay===700).fn();
  const dialog=app.added.find(node=>node.tag==='dialog');assert(dialog.open);
  assert(dialog.children.some(node=>node.textContent===message));assert.equal(app.stats().permissionCalls,0);
  const actions=dialog.children.find(node=>node.tag==='div' && node.children.some(child=>child.tag==='button'));
  actions.children[0].events.click();
  for(let i=0;i<4;i++)await new Promise(resolve=>setImmediate(resolve));
  assert.equal(app.stats().permissionCalls,1);assert.equal(app.stats().subscriptions,1);assert.equal(app.stats().posted,1);
  // The mocked configuration is disabled: permission and registration must still work.
  let prompted=0;
  app.events.beforeinstallprompt({preventDefault(){},prompt:async()=>prompted++,userChoice:Promise.resolve({outcome:'accepted'})});
  await app.installed[0].events.click();assert.equal(prompted,1);
  app.events.appinstalled();assert(app.installed[0].hidden);
  app=await boot({ios:true});app.timers.find(timer=>timer.delay===700).fn();assert.equal(app.stats().permissionCalls,0);
  assert(app.added.find(node=>node.tag==='dialog').children.some(node=>node.textContent.includes('آیفون')));
  app=await boot({permission:'denied'});assert(!app.timers.some(timer=>timer.delay===700));assert.equal(app.stats().permissionCalls,0);
  console.log('PASS: detected install/open actions, no install in PWA, old app redirect, exact consent copy, native permission only after click, registration while sending disabled, iOS and denied-permission paths');
})().catch(error=>{console.error(error);process.exitCode=1;});
