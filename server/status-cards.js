(() => {
  const mount=document.getElementById('studioMonitoringMount');if(!mount)return;
  let enabled={};try{enabled=JSON.parse(mount.dataset.enabled||'{}');}catch{}
  const keys={upload:'آپلود',record:'ضبط',audio:'آخرین صدا',video:'آخرین تصویر',quality_studio:'کیفیت نرم‌افزار ویندوزی',quality_live:'کیفیت دستگاه قدیمی',obs_stream:'استریم OBS',obs_receive:'دریافت تصویر از OBS'};
  const panel=document.createElement('div');panel.className='studio-status-grid';mount.prepend(panel);const nodes={};
  const style=document.createElement('style');style.textContent='.studio-status-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(145px,1fr));gap:8px;margin:0 0 12px}.studio-status-card{border-radius:11px;padding:12px;border:1px solid #ffffff25;background:#9d2535;color:white;min-height:80px}.studio-status-card.healthy{background:var(--radar-healthy-color,#16815c)}.studio-status-card small{display:block;font-size:11px;opacity:.8;margin-bottom:8px}.studio-status-card strong{font-size:14px;display:block;overflow-wrap:anywhere}.studio-status-card[hidden]{display:none!important}';document.head.append(style);
  for(const [key,label]of Object.entries(keys)){const card=document.createElement('div');card.className='studio-status-card';card.dataset.cardKey=key;const title=document.createElement('small');title.textContent=label;const value=document.createElement('strong');value.textContent='در انتظار وضعیت';card.append(title,value);panel.append(card);nodes[key]={card,value};}
  const links={link_peer:'hakamPeerCard',link_asia:'hakamLinkCard',link_hakam:'hakamPingCard'};Object.assign(keys,{link_peer:'لینک حکم ۲ تا حکم ۳',link_asia:'لینک از آسیاتک تا حکم',link_hakam:'لینک از حکم ۱ تا حکم ۳'});
  function visibility(){for(const [key,node]of Object.entries(nodes))node.card.hidden=enabled[key]===false;for(const [key,id]of Object.entries(links)){const card=document.getElementById(id);if(card)card.hidden=enabled[key]===false;}}
  const digits=value=>Number(value).toLocaleString('fa-IR');
  function age(value){if(value==null)return 'فایلی نرسیده';if(window.zrmmFileAge)return window.zrmmFileAge(value);return digits(value)+' ثانیه پیش';}
  function set(key,text,healthy){const node=nodes[key];node.value.textContent=text;node.card.classList.toggle('healthy',!!healthy);}
  function quality(key,data){if(!data)return set(key,'تصویری دریافت نمی‌شود',false);const size=digits(data.width)+' × '+digits(data.height);const fps=data.fps?digits(data.fps)+' فریم':'';set(key,size+(fps?' · '+fps:''),true);}
  window.addEventListener('studio:status',event=>{const d=event.detail;if(!d){for(const key of Object.keys(nodes))set(key,'وضعیت در دسترس نیست',false);return;}
    const uploading=[d.audio,d.video].some(t=>t?.state==='uploading'||t?.last_received_age!=null&&t.last_received_age<20);
    set('upload',uploading?'در حال دریافت':'ارسال متوقف',uploading);const recording=!!(d.connected&&(d.audio?.recording||d.video?.recording));set('record',recording?'در حال ضبط':'ضبط متوقف',recording);
    for(const key of ['audio','video'])set(key,age(d[key]?.last_received_age),d[key]?.last_received_age!=null&&d[key].last_received_age<20);
    quality('quality_studio',d.video_quality?.studio);quality('quality_live',d.video_quality?.live);
    const streaming=d.connected&&(d.obs_stream_status===true||['active','streaming','started'].includes(d.obs_stream_status));set('obs_stream',streaming?'فعال':'غیرفعال',streaming);set('obs_receive',d.connected&&d.obs_video_receiving?'تصویر دریافت می‌شود':'تصویر دریافت نمی‌شود',d.connected&&d.obs_video_receiving);
  });
  const setting=document.getElementById('radarStatusCardSettings'),message=document.getElementById('radarStatusCardMessage');
  setting?.addEventListener('change',async event=>{const box=event.target.closest('input[data-status-card]');if(!box)return;const key=box.dataset.statusCard,before=enabled[key]!==false;box.disabled=true;try{const form=new FormData();form.append('action','save_status_card');form.append('card_key',key);form.append('is_active',box.checked?'1':'0');form.append('csrf',setting.dataset.csrf);const response=await fetch('radar_api.php',{method:'POST',body:form,credentials:'same-origin',cache:'no-store'});const data=await response.json();if(!response.ok||!data.ok)throw Error(data.message||'ذخیره انجام نشد.');enabled[key]=box.checked;mount.dataset.enabled=JSON.stringify(enabled);visibility();if(message)message.textContent='نمایش «'+keys[key]+'» ذخیره شد.';}catch(error){box.checked=before;if(message)message.textContent=error.message;}finally{box.disabled=false;}});
  visibility();
})();
