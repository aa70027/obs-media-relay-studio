const CACHE_NAME='zrmm-pwa-v3';
const ASSETS=['/live/assets/logo/favicon-16x16.png','/live/assets/logo/favicon-32x32.png',
  '/live/assets/logo/favicon.ico','/live/assets/logo/android-chrome-192x192.png',
  '/live/assets/logo/android-chrome-512x512.png','/live/assets/logo/apple-touch-icon.png'];
const ASSET_SET=new Set(ASSETS);
self.addEventListener('install',event=>event.waitUntil((async()=>{
  const cache=await caches.open(CACHE_NAME);await Promise.allSettled(ASSETS.map(asset=>cache.add(asset)));await self.skipWaiting();
})()));
self.addEventListener('activate',event=>event.waitUntil((async()=>{
  const names=await caches.keys();await Promise.all(names.filter(name=>name.startsWith('zrmm-pwa-') && name!==CACHE_NAME).map(name=>caches.delete(name)));await self.clients.claim();
})()));
self.addEventListener('fetch',event=>{
  if(event.request.method!=='GET')return;
  const url=new URL(event.request.url);
  if(url.origin!==self.location.origin || !ASSET_SET.has(url.pathname))return;
  event.respondWith(caches.match(event.request).then(cached=>cached || fetch(event.request)));
});
self.addEventListener('push',event=>event.waitUntil((async()=>{
  let payload={};try{payload=event.data?.json() || {};}catch{}
  await self.registration.showNotification(payload.title || 'پخش زندهٔ حسینیه احمدی',{
    body:payload.body || 'پخش زنده آغاز شده است.',icon:'/live/assets/logo/android-chrome-192x192.png',
    badge:'/live/assets/logo/favicon-32x32.png',lang:'fa',dir:'rtl',
    tag:'zrmm-live-'+(payload.event || 'current'),renotify:false,
    timestamp:Math.floor((payload.created || Date.now()/1000)*1000),
    data:{url:'/live/live.php',event:payload.event},
    actions:[{action:'watch',title:'تماشای پخش زنده'}]
  });
})()));
self.addEventListener('notificationclick',event=>{
  event.notification.close();
  event.waitUntil((async()=>{
    const target=new URL('/live/live.php',self.location.origin).href;
    const windows=await clients.matchAll({type:'window',includeUncontrolled:true});
    const current=windows.find(client=>new URL(client.url).origin===self.location.origin && new URL(client.url).pathname==='/live/live.php');
    if(current){await current.focus();return;}
    await clients.openWindow(target);
  })());
});
