(() => {
  'use strict';const raw=document.getElementById('zrmmAccessPolicy');if(!raw)return;let p;try{p=JSON.parse(raw.textContent).permissions;}catch{return;}
  const can=(key,level=1)=>(p[key]||0)>=level,tab=new URLSearchParams(location.search).get('tab')||'general';
  function scope(url){let u;try{u=new URL(url,location.href);}catch{return null;}if(u.origin!==location.origin)return null;const f=u.pathname.split('/').pop();if(f==='control.php'){const t=u.searchParams.get('tab')||'general';if(t==='settings'&&u.searchParams.get('settings_tab')==='windows')return 'clients';if(t==='settings'&&u.searchParams.get('settings_tab')==='recordings')return 'recordings_settings';return t==='chart'?'monitoring':t;}return {'admin.php':'users','access.php':u.searchParams.get('view')==='users'?'users':'access','finance.php':'finance','recordings.php':'archive','live.php':'live','radio.php':'live','studio-control.php':'general'}[f]||null;}
  function disable(node){if(!node.disabled)node.disabled=true;node.title='نقش شما در این بخش فقط اجازهٔ مشاهده دارد.';}
  function apply(){
    document.querySelectorAll('a[href]').forEach(a=>{const key=scope(a.getAttribute('href'));if(key&&!can(key))a.hidden=true;});
    for(const [id,key]of [['studioSources','sources'],['obsPanel','sources'],['windowsClientSettings','clients'],['windowsMediaSettings','clients']]){const e=document.getElementById(id);if(e){if(!can(key))e.hidden=true;else if(!can(key,2))e.querySelectorAll('input,select,button:not(#obsRefresh)').forEach(disable);}}
    document.querySelectorAll('form').forEach(form=>{if(form.method.toLowerCase()!=='post'&&!['radarForm','hakamPingForm','recordingSettingsForm'].includes(form.id))return;let key=scope(form.action)||tab;const action=form.querySelector('input[name=action]')?.value||'';if(/login_device|trusted_ip/.test(action))key='sessions';if(/^(tci_|asiatech|irancell)/.test(action))key='credit';if(!can(key,2))form.querySelectorAll('button[type=submit],input[type=submit],input:not([type=hidden]),select,textarea').forEach(disable);});
    if(!can('radar',2))for(const id of ['radarClearLogsBtn','radarSaveBtn','hakamPingForm','radarStatusCardSettings']){const e=document.getElementById(id);if(e){if(e.matches('button'))disable(e);else e.querySelectorAll('button,input,select').forEach(disable);}}
    if(!can('sources',2))for(const id of ['studioSourceChange','obsSetScene','obsSetCamera']){const e=document.getElementById(id);if(e)disable(e);}
    if(!can('clients',2))for(const id of ['windowsApplySettings','windowsReadSettings','windowsSaveMedia']){const e=document.getElementById(id);if(e)disable(e);}
  }
  apply();let timer;const observer=new MutationObserver(()=>{clearTimeout(timer);timer=setTimeout(apply,80);});observer.observe(document.body,{childList:true,subtree:true});window.addEventListener('pagehide',()=>{observer.disconnect();clearTimeout(timer);});
})();
