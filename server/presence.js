(() => {
  'use strict';if(window.zrmmPresenceLoaded)return;window.zrmmPresenceLoaded=true;
  let busy=false,last=0;
  const active=()=>!document.hidden||[...document.querySelectorAll('audio,video')].some(m=>!m.paused&&!m.ended&&m.readyState>=2);
  async function beat(){
    if(busy||!active()||Date.now()-last<45000)return;busy=true;
    try{const response=await fetch('/live/presence-api.php',{method:'POST',credentials:'same-origin',cache:'no-store',headers:{'X-ZRMM-Presence':'1'},signal:AbortSignal.timeout(10000)});if(!response.ok||response.redirected)return;const d=await response.json();if(!d.ok)return;last=Date.now();
      const count=Number(d.online_count).toLocaleString('fa-IR');for(const n of document.querySelectorAll('.top-stats-badge,[data-online-count]'))n.textContent=count;
      for(const n of document.querySelectorAll('.top-stats-icon')){n.dataset.tooltip='کاربران آنلاین: '+count+' — بازدید در ۶ ساعت گذشته و در روز جاری';n.setAttribute('aria-label','کاربران آنلاین: '+count);}
    }catch{}finally{busy=false;}
  }
  let timer;function start(){if(!timer)timer=setInterval(beat,60000);beat();}
  start();document.addEventListener('visibilitychange',()=>{if(!document.hidden)beat();});window.addEventListener('pageshow',start);window.addEventListener('pagehide',()=>{clearInterval(timer);timer=null;});
})();
