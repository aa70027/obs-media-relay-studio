(() => {
  const grid=document.getElementById('cameraGrid'), status=document.getElementById('cameraStatus');
  const auto=document.getElementById('autoRefreshCameras');let active=false,deadline=0,timer,busy=false;
  const cards=new Map();
  async function refresh() {
    if(busy||document.hidden) return;busy=true;
    try {
      const response=await fetch('windows-camera.php?data=1',{cache:'no-store',credentials:'same-origin',signal:AbortSignal.timeout(10000)});
      if(!response.ok) throw new Error('فهرست دوربین‌ها دریافت نشد.');
      const inventory=await response.json();const ids=new Set(inventory.cameras.map(c=>c.id));
      for(const [id,card] of cards) if(!ids.has(id)) {card.remove();cards.delete(id);}
      for(const camera of inventory.cameras) {
        let card=cards.get(camera.id);
        if(!card) {
          card=document.createElement('section');card.className='camera-card';
          const title=document.createElement('h2'),link=document.createElement('a'),image=document.createElement('img'),message=document.createElement('p');
          link.target='_blank';link.rel='noopener';link.append(image);card.append(title,link,message);grid.append(card);cards.set(camera.id,card);
          image.addEventListener('load',()=>message.textContent='عکس فشرده؛ برای عکس اصلی کلیک کنید.');
          image.addEventListener('error',()=>message.textContent='تصویر آماده نیست؛ اتصال کلاینت و دوربین را بررسی کنید.');
        }
        card.querySelector('h2').textContent=camera.name;
        const stamp=Date.now();card.querySelector('a').href=`windows-camera.php?id=${camera.id}&original=1&ts=${stamp}`;
        const image=card.querySelector('img');image.alt=camera.name;image.src=`windows-camera.php?id=${camera.id}&ts=${stamp}`;
      }
      status.textContent=!inventory.cameras.length?'در کلاینت ویندوزی دوربین تعریف کنید و نسخهٔ جدید را اجرا کنید.':
        inventory.connected?'تصاویر هنگام درخواست از کلاینت دریافت می‌شوند.':inventory.supported?'کلاینت ویندوزی در دسترس نیست.':'برای دریافت عکس فشرده، نسخهٔ جدید کلاینت ویندوزی را اجرا کنید.';
    }catch(error){status.textContent=error.message;}finally{busy=false;}
  }
  function stop() {active=false;clearInterval(timer);auto.dataset.state='stopped';auto.textContent='متوقف';}
  auto.addEventListener('click',()=>{
    if(active) {stop();return;}
    active=true;deadline=Date.now()+30*60*1000;auto.dataset.state='running';auto.textContent='رفرش خودکار فعال';refresh();
    clearInterval(timer);timer=setInterval(()=>{if(Date.now()>=deadline)stop();else refresh();},10000);
  });
  document.getElementById('refreshCameras').addEventListener('click',refresh);
  document.addEventListener('visibilitychange',()=>{if(active&&Date.now()>=deadline)stop();});
  window.addEventListener('pagehide',()=>clearInterval(timer));refresh();
})();
