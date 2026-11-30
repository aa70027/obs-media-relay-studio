(() => {
  if (window.__zrmmPwaReady) return;
  window.__zrmmPwaReady = true;
  const MANIFEST='/live/assets/logo/site.webmanifest', API='/live/push-api.php';
  const APP_ID=new URL('/',location.origin).href;
  const IOS=/iPhone|iPad|iPod/.test(navigator.userAgent) || navigator.platform==='MacIntel' && navigator.maxTouchPoints>1;
  const ANDROID=/Android/.test(navigator.userAgent);
  const CHROMIUM=/Chrome|Chromium|Edg\//.test(navigator.userAgent) && !IOS;
  const SAFARI=/Safari/.test(navigator.userAgent) && !/Chrome|Chromium|Edg\//.test(navigator.userAgent);
  const HOME=['/','/index.html','/pwa','/pwa/','/pwa/index.php'].includes(location.pathname);
  const PWA_PAGE=!!document.body.dataset.pwaEntry || location.pathname.startsWith('/pwa/');
  const standalone=()=>navigator.standalone===true || ['standalone','minimal-ui','window-controls-overlay'].some(mode=>matchMedia('(display-mode: '+mode+')').matches);
  const session={get(key){try{return sessionStorage.getItem(key);}catch{return null;}},set(key,value){try{sessionStorage.setItem(key,value);}catch{}}};
  const local={get(key){try{return localStorage.getItem(key);}catch{return null;}},set(key,value){try{localStorage.setItem(key,value);}catch{}}};
  const icon='<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4"/></svg>';
  let deferred=null, installed=false, installedThisVisit=false, checked=false, dialog, toastTimer, configPromise, subscriptionTask;
  if(HOME && standalone() && !PWA_PAGE) {location.replace('/pwa/'+location.search+location.hash);return;}
  const style=document.createElement('link');style.rel='stylesheet';style.href='/live/assets/css/pwa-app.css?v=20261112-3';document.head.append(style);
  if(!document.querySelector('link[rel="manifest"]')) {const link=document.createElement('link');link.rel='manifest';link.href=MANIFEST;document.head.append(link);}
  const registration='serviceWorker' in navigator ? navigator.serviceWorker.register('/sw.js',{scope:'/',updateViaCache:'none'}) : Promise.reject(new Error('Service worker unavailable'));
  registration.catch(()=>{});
  function toast(message) {
    let node=document.getElementById('zrmmAppToast');
    if(!node){node=document.createElement('div');node.id='zrmmAppToast';node.className='zrmm-app-toast';node.role='status';node.setAttribute('aria-live','polite');document.body.append(node);}
    clearTimeout(toastTimer);node.textContent=message;node.hidden=false;toastTimer=setTimeout(()=>node.hidden=true,6500);
  }
  function modal(title,text,buttons,hint='') {
    if(dialog){dialog.close();dialog.remove();}
    dialog=document.createElement('dialog');dialog.className='zrmm-app-dialog';dialog.dir='rtl';dialog.setAttribute('aria-labelledby','zrmmAppDialogTitle');
    const mark=document.createElement('div');mark.className='zrmm-app-dialog-icon';mark.innerHTML=icon;
    const heading=document.createElement('h2');heading.id='zrmmAppDialogTitle';heading.textContent=title;
    const content=document.createElement('p');content.className='zrmm-app-dialog-text';content.textContent=text;
    dialog.append(mark,heading,content);
    if(hint){const help=document.createElement('p');help.className='zrmm-app-dialog-hint';help.textContent=hint;dialog.append(help);}
    const actions=document.createElement('div');actions.className='zrmm-app-dialog-actions';
    for(const spec of buttons){const button=document.createElement('button');button.type='button';button.textContent=spec.text;button.className=spec.primary?'zrmm-app-primary':'zrmm-app-secondary';
      button.addEventListener('click',()=>{const current=dialog;current.close();current.remove();if(dialog===current) dialog=null;spec.action?.();});actions.append(button);}
    dialog.append(actions);document.body.append(dialog);
    if(typeof dialog.showModal==='function')dialog.showModal();else dialog.setAttribute('open','');
    actions.querySelector('button')?.focus();
  }
  function installGuide() {
    let text;
    if(IOS) text='۱. در مرورگر دکمهٔ اشتراک‌گذاری (Share) را بزنید.\n۲. گزینهٔ افزودن به صفحهٔ اصلی (Add to Home Screen) را انتخاب کنید.\n۳. برنامه را از آیکون جدید روی صفحهٔ اصلی باز کنید.';
    else if(SAFARI) text='از منوی File مرورگر، گزینهٔ Add to Dock را انتخاب کنید؛ سپس برنامه را از آیکون آن باز کنید.';
    else text='از منوی مرورگر یا علامت نصب کنار نوار آدرس، گزینهٔ «نصب برنامه» یا «افزودن به صفحهٔ اصلی» را انتخاب کنید.';
    modal('نصب برنامهٔ حسینیه احمدی',text,[{text:'متوجه شدم',primary:true}],
      'اگر قبلاً برنامه را نصب کرده‌اید، می‌توانید آن را از آیکون موجود روی دستگاه باز کنید.');
  }
  function canLaunch() {
    const version=Number(navigator.userAgent.match(/(?:Chrome|Chromium|Edg)\/(\d+)/)?.[1] || 0);
    return CHROMIUM && (ANDROID || version>=139);
  }
  function showAppActions() {
    const hidden=PWA_PAGE || standalone();
    document.querySelectorAll('[data-app-install]').forEach(button=>button.hidden=hidden || installed || !(deferred || checked && (CHROMIUM || SAFARI || IOS)));
    document.querySelectorAll('[data-app-open]').forEach(link=>{link.hidden=hidden || !installed || !canLaunch();link.href='/pwa/?launch=1';link.target='_blank';link.rel='noopener';});
    if(standalone())document.querySelectorAll('.brand[href="/"]').forEach(link=>link.href='/pwa/');
  }
  async function checkInstalled() {
    if(typeof navigator.getInstalledRelatedApps==='function') {
      try {
        const related=await navigator.getInstalledRelatedApps();
        installed=installedThisVisit || related.some(app=>app.platform==='webapp' && (app.id===APP_ID || app.url && new URL(app.url,location.origin).origin===location.origin && new URL(app.url,location.origin).pathname===MANIFEST));
      } catch { /* Unknown stays unknown; local storage is not proof of installation. */ }
    }
    checked=true;showAppActions();
  }
  window.addEventListener('beforeinstallprompt',event=>{event.preventDefault();deferred=event;showAppActions();});
  window.addEventListener('appinstalled',()=>{deferred=null;installed=installedThisVisit=true;showAppActions();});
  window.addEventListener('pageshow',checkInstalled);
  matchMedia('(display-mode: standalone)').addEventListener?.('change',showAppActions);
  document.querySelectorAll('[data-app-install]').forEach(button=>button.addEventListener('click',async()=>{
    if(!deferred){installGuide();return;}
    const prompt=deferred;deferred=null;
    try{await prompt.prompt();await prompt.userChoice;}catch{installGuide();}
    showAppActions();
  }));
  document.querySelectorAll('[data-app-open]').forEach(link=>link.addEventListener('click',()=>{
    // A real top-level, noopener link allows supported browsers/OS link capturing.
    toast('اگر برنامه باز نشد، آن را از آیکون روی دستگاه اجرا کنید. باز شدن لینک‌ها تابع تنظیمات مرورگر است.');
  }));
  function pushSupported() {
    return isSecureContext && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window && (!IOS || standalone());
  }
  function config(refresh=false) {
    if(!configPromise || refresh) configPromise=fetch(API,{credentials:'same-origin',cache:'no-store'}).then(async response=>{
      if(!response.ok)throw new Error('Notification service unavailable');return response.json();
    }).catch(error=>{configPromise=null;throw error;});
    return configPromise;
  }
  function keyBytes(value){const raw=atob(value.replace(/-/g,'+').replace(/_/g,'/')+'='.repeat((4-value.length%4)%4));return Uint8Array.from(raw,char=>char.charCodeAt(0));}
  async function postSubscription(sub,operation='subscribe') {
    for(let attempt=0;attempt<2;attempt++) {
      const data=await config(attempt>0);
      const response=await fetch(API,{method:'POST',credentials:'same-origin',headers:{'Content-Type':'application/json','X-CSRF-Token':data.csrf},body:JSON.stringify({operation,subscription:sub.toJSON()})});
      if(response.status===403 && attempt===0)continue;
      if(!response.ok)throw new Error('Registration failed');return;
    }
  }
  async function subscribe() {
    if(subscriptionTask)return subscriptionTask;
    subscriptionTask=(async()=>{
      const [reg,data]=await Promise.all([registration,config()]);
      await navigator.serviceWorker.ready;
      let sub=await reg.pushManager.getSubscription();
      if(!sub)sub=await reg.pushManager.subscribe({userVisibleOnly:true,applicationServerKey:keyBytes(data.public_key)});
      await postSubscription(sub);local.set('zrmm-push-optout','0');
    })();
    try{await subscriptionTask;}finally{subscriptionTask=null;}
  }
  async function enablePush() {
    if(!pushSupported()){showNotifications();return;}
    let permission=Notification.permission;
    // Called directly from the user's click, before any network await.
    try{if(permission==='default')permission=await Notification.requestPermission();}
    catch{toast('مرورگر اجازهٔ نمایش درخواست مجوز را نداد. از تنظیمات سایت در مرورگر اقدام کنید.');return;}
    if(permission!=='granted'){toast(permission==='denied'?'مجوز اعلان داده نشد. بعداً می‌توانید از تنظیمات مرورگر آن را تغییر دهید.':'درخواست مجوز لغو شد.');return;}
    try{await subscribe();toast('مجوز دریافت اعلان شروع پخش ثبت شد.');}
    catch{toast('مجوز مرورگر دریافت شد، اما ثبت در سرویس اعلان انجام نشد. دوباره تلاش کنید.');}
  }
  async function disablePush() {
    try {
      const reg=await registration,sub=await reg.pushManager.getSubscription();
      if(sub){await postSubscription(sub,'unsubscribe');await sub.unsubscribe();}
      local.set('zrmm-push-optout','1');toast('اعلان شروع پخش برای این دستگاه غیرفعال شد.');
    }catch{toast('تغییر وضعیت اعلان انجام نشد؛ دوباره تلاش کنید.');}
  }
  function showNotifications() {
    const text='اجازه میخواهیم که شروع پخش زنده را همیشه به شما اطلاع رسانی کنیم .';
    if(IOS && !standalone()) {
      modal('همراه شروع پخش زنده باشید',text,[{text:'راهنمای نصب و فعال‌سازی',primary:true,action:installGuide},{text:'بعداً'}],
        'در آیفون و آیپد، دریافت اعلان پس از نصب برنامه روی صفحهٔ اصلی و اجرای آن از آیکون برنامه فعال می‌شود.');return;
    }
    if(!pushSupported()) {
      modal('اعلان شروع پخش',text,[{text:'متوجه شدم',primary:true}],
        'این مرورگر از اعلان وب پشتیبانی نمی‌کند. با یک مرورگر سازگار یا نسخهٔ نصب‌شدهٔ برنامه وارد شوید.');return;
    }
    if(Notification.permission==='denied') {
      modal('مجوز اعلان مسدود است',text,[{text:'متوجه شدم',primary:true}],
        'برای فعال کردن، در تنظیمات این سایت در مرورگر، مجوز Notifications را روی Allow بگذارید؛ سپس دوباره این دکمه را بزنید.');return;
    }
    if(Notification.permission==='granted' && local.get('zrmm-push-optout')!=='1') {
      modal('اعلان شروع پخش',text,[{text:'تازه‌سازی ثبت دستگاه',primary:true,action:enablePush},{text:'خاموش کردن در این دستگاه',action:disablePush},{text:'بستن'}],
        'مجوز مرورگر داده شده است. ارسال اعلان شروع پخش تابع تنظیم مدیریت سایت است.');return;
    }
    modal('همراه شروع پخش زنده باشید',text,[{text:'اجازه می‌دهم',primary:true,action:enablePush},{text:'بعداً'}],
      'فقط شروع پخش زنده اطلاع‌رسانی می‌شود. مجوز نهایی را در پنجرهٔ خود مرورگر تأیید می‌کنید.');
  }
  let pushButtons=[...document.querySelectorAll('[data-push-button]')];
  if(!pushButtons.length) {
    const button=document.createElement('button');button.type='button';button.className='zrmm-push-float';button.innerHTML=icon;
    button.title='اعلان شروع پخش';button.setAttribute('aria-label','تنظیم اعلان شروع پخش');document.body.append(button);pushButtons=[button];
  }
  pushButtons.forEach(button=>button.addEventListener('click',showNotifications));
  checkInstalled();
  if(pushSupported() && Notification.permission==='granted' && local.get('zrmm-push-optout')!=='1') subscribe().catch(()=>{});
  // Independent of the administrator's sending switch. Never request native permission without a click.
  if((!('Notification' in window) || Notification.permission==='default') && !session.get('zrmm-push-soft-prompt')) {
    session.set('zrmm-push-soft-prompt','1');setTimeout(showNotifications,700);
  }
})();
