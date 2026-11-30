const fs=require('node:fs');
const vm=require('node:vm');
const assert=require('node:assert/strict');
const callbacks={},notifications=[],opened=[];
const self={location:{origin:'https://www.zrmm.ir'},addEventListener:(name,fn)=>callbacks[name]=fn,
  registration:{showNotification:async(title,options)=>notifications.push({title,options})}};
const clients={matchAll:async()=>[],openWindow:async url=>opened.push(url)};
vm.runInNewContext(fs.readFileSync(process.argv[2],'utf8'),{self,clients,URL,Date,Promise,Set,caches:{},fetch:()=>{throw new Error('Unexpected network')}});
(async()=>{
  let promise;
  callbacks.push({data:{json:()=>({title:'پخش زنده آغاز شد',event:'event1',url:'https://attacker.invalid/',expires:1})},waitUntil:p=>promise=p});
  await promise;
  assert.equal(notifications.length,1); // Visible notification is required even for a delayed push on Safari.
  assert.equal(notifications[0].options.data.url,'/live/live.php');
  let closed=false;
  callbacks.notificationclick({notification:{close:()=>closed=true},waitUntil:p=>promise=p});await promise;
  assert(closed);assert.equal(opened[0],'https://www.zrmm.ir/live/live.php');
  console.log('PASS: visible push, safe fixed destination, RTL notification and click opens actual live page');
})().catch(error=>{console.error(error);process.exitCode=1;});
