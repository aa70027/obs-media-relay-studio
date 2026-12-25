(() => {
  const settingsRoot=document.getElementById('recordingSettings'), archive=document.getElementById('recordingsArchive');
  if(!settingsRoot&&!archive) return;
  const byId=id=>document.getElementById(id), csrf=(settingsRoot||archive).dataset.csrf;
  const number=n=>Number(n||0).toLocaleString('fa-IR');
  const date=(stamp,clock=false)=>new Intl.DateTimeFormat('fa-IR',{timeZone:'Asia/Tehran',year:'numeric',month:'long',day:'numeric',...(clock?{hour:'2-digit',minute:'2-digit',second:'2-digit',hour12:false}:{})}).format(new Date(stamp*1000));
  const clock=stamp=>new Intl.DateTimeFormat('fa-IR',{timeZone:'Asia/Tehran',hour:'2-digit',minute:'2-digit',second:'2-digit',hour12:false}).format(new Date(stamp*1000));
  const size=bytes=>bytes>=1073741824?number((bytes/1073741824).toFixed(2))+' گیگابایت':number((bytes/1048576).toFixed(1))+' مگابایت';
  const duration=seconds=>{const h=Math.floor(seconds/3600),m=Math.floor(seconds%3600/60),s=Math.floor(seconds%60);return(h?number(h)+' ساعت و ':'')+(m?number(m)+' دقیقه و ':'')+number(s)+' ثانیه';};
  const states={recording:'در حال ضبط',waiting:'در انتظار آماده‌سازی خروجی',processing:'در حال ساخت فایل',ready:'آمادهٔ پخش و دانلود',failed:'نیازمند بازسازی'};
  let latest, busy=false, actionBusy=false, editorOpen=false, timer;
  function localInput(stamp) {
    const parts=Object.fromEntries(new Intl.DateTimeFormat('en-CA',{timeZone:'Asia/Tehran',year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',hourCycle:'h23'}).formatToParts(new Date(stamp*1000)).map(p=>[p.type,p.value]));
    return `${parts.year}-${parts.month}-${parts.day}T${parts.hour}:${parts.minute}`;
  }
  function message(id,text,error=false){const node=byId(id);node.textContent=text;node.classList.toggle('error',error);}
  async function api(payload) {
    const response=await fetch('/live/recordings-api.php',{method:payload?'POST':'GET',credentials:'same-origin',cache:'no-store',
      headers:payload?{'Content-Type':'application/json','X-CSRF-Token':csrf}:{},body:payload?JSON.stringify(payload):undefined,signal:AbortSignal.timeout(16000)});
    const data=await response.json();
    if(!response.ok||data.error){const error=new Error(data.error||'عملیات آرشیو ناموفق بود.');error.status=response.status;throw error;}
    return data;
  }
  function text(parent,tag,value,cls){const node=document.createElement(tag);node.textContent=value;if(cls)node.className=cls;parent.append(node);return node;}
  function button(parent,title,handler,kind='ghost'){const node=text(parent,'button',title,'btn '+kind);node.type='button';node.addEventListener('click',handler);return node;}
  function link(parent,title,url){const node=text(parent,'a',title,'btn ghost');node.href=url;return node;}
  async function action(payload) {
    if(actionBusy)return;actionBusy=true;
    try {await api(payload);editorOpen=false;await refresh(true);}
    catch(error){message('recordingsMessage',error.message,true);}
    finally{actionBusy=false;}
  }
  function finalize(row,container) {
    if(editorOpen)return;editorOpen=true;
    const form=document.createElement('form');form.className='recording-finalize';
    function field(title,type,value){const label=text(form,'label',title),node=document.createElement('input');node.type=type;node.value=value||'';node.required=type!=='text';node.maxLength=160;label.append(node);return node;}
    const title=field('عنوان فایل (اختیاری)','text',row.title);
    const person=field('نام فرد نهایی‌کننده برای ثبت در مشخصات فایل','text',row.declared_by||archive.dataset.person);person.required=true;
    const at=field('تاریخ و ساعت نهایی‌سازی — به وقت تهران','datetime-local',localInput(row.declared_at||latest.server_time));
    text(form,'p','هویت حساب انجام‌دهنده و زمان واقعی عملیات نیز به‌صورت خودکار و جداگانه ثبت می‌شوند.');
    const actions=document.createElement('div');actions.className='recording-actions';
    const save=text(actions,'button','ذخیرهٔ نهایی','btn primary');save.type='submit';
    button(actions,'انصراف',()=>{form.remove();editorOpen=false;});form.append(actions);
    form.addEventListener('submit',async event=>{
      event.preventDefault();if(!form.reportValidity())return;
      save.disabled=true;
      try {await api({action:'pin',id:row.id,title:title.value.trim(),declared_by:person.value.trim(),declared_at_local:at.value});editorOpen=false;await refresh(true);}
      catch(error){message('recordingsMessage',error.message,true);save.disabled=false;}
    });container.append(form);person.focus();
  }
  function render(data) {
    const list=byId('recordingsList');list.replaceChildren();let currentDay='',group;
    for(const row of data.items) {
      const day=date(row.started);
      if(day!==currentDay){currentDay=day;group=document.createElement('section');group.className='recording-day';text(group,'h3',day);list.append(group);}
      const card=document.createElement('article');card.className='recording-row';const info=document.createElement('div');
      text(info,'h4',row.title||'ضبط '+clock(row.started));
      text(info,'span',row.pinned?'ذخیره‌شدهٔ نهایی':'موقت اخیر','recording-badge'+(row.pinned?' final':''));
      text(info,'p',states[row.state]||row.state);
      text(info,'p','شروع: '+clock(row.started)+' · مدت: '+duration(row.ended-row.started)+' · منبع: '+(row.source==='legacy'?'سامانهٔ قدیم':'ویندوز'));
      if(row.declared_at)text(info,'p','نهایی‌سازی: '+date(row.declared_at,true)+' · '+(row.declared_by||''));
      if(data.capabilities.manage&&row.finalized_at) text(info,'p','حساب ثبت‌کننده: '+row.finalized_by+' · زمان واقعی ثبت: '+date(row.finalized_at,true));
      if(data.capabilities.manage)text(info,'p',row.visible?'نمایش به کاربران: مجاز در صورت فعال بودن دسترسی عمومی':'نمایش به کاربران: مخفی');
      if(row.error&&row.error!=='__rebuild_raw__'){const details=document.createElement('details');text(details,'summary','جزئیات آماده‌سازی');text(details,'p',row.error);info.append(details);}
      const controls=document.createElement('div');controls.className='recording-actions';
      if(row.state==='ready') {
        for(const [kind,bytes,label] of [['video',row.video_bytes,'تصویر و صدا'],['audio',row.audio_bytes,'فقط صدا']]){
          if(!bytes)continue;
          const query=new URLSearchParams({id:row.id,kind});
          link(controls,'پخش '+label,'recordings.php?'+new URLSearchParams({play:row.id,kind}));
          link(controls,'دانلود '+label+' · '+size(bytes),'recordings-media.php?'+query+'&download=1');
        }
      }
      if(data.capabilities.manage){
        button(controls,row.pinned?'ویرایش مشخصات نهایی':'ذخیرهٔ نهایی',()=>finalize(row,info),'primary');
        if(row.pinned)button(controls,'تبدیل به موقت',()=>{if(confirm('حفاظت از حذف برداشته شود؟ فایل‌های موقت خارج از تعداد نگهداری، خودکار حذف می‌شوند.'))action({action:'unpin',id:row.id});});
        button(controls,row.visible?'مخفی از کاربران':'نمایش به کاربران',()=>action({action:'visibility',id:row.id,visible:!row.visible}));
        if(['failed','waiting'].includes(row.state))button(controls,'بازسازی از فایل‌های دریافتی',()=>action({action:'retry',id:row.id}));
      }
      card.append(info,controls);group.append(card);
    }
    if(!data.items.length)text(list,'p','هنوز فایل قابل نمایشی وجود ندارد.');
    let status='تعداد فایل‌ها: '+number(data.items.length)+' · جدیدترین ضبط‌ها در ابتدا نمایش داده می‌شوند.';
    if(data.free_bytes!=null)status+=' · فضای خالی: '+size(data.free_bytes);
    if(data.last_error)status+=' · '+data.last_error;
    message('recordingsMessage',status,!!data.last_error);
  }
  async function refresh(force=false){
    if(busy||!archive||!force&&(document.hidden||editorOpen||actionBusy))return;busy=true;
    try{latest=await api();render(latest);}catch(error){if(error.status===403)byId('recordingsList').replaceChildren();message('recordingsMessage',error.message,true);}finally{busy=false;}
  }
  if(settingsRoot) {
    const form=byId('recordingSettingsForm');
    api().then(data=>{
      if(!data.capabilities.configure)throw new Error('تنظیمات فقط برای مدیر اصلی در دسترس است.');
      for(const [key,value]of Object.entries(data.settings)){const input=form.elements.namedItem(key);if(!input)continue;if(input.type==='checkbox')input.checked=value;else input.value=value;}
      message('recordingSettingsMessage','تنظیمات آماده است. فایل‌های نهایی از پاک‌سازی خودکار محافظت می‌شوند.');
    }).catch(error=>message('recordingSettingsMessage',error.message,true));
    form.addEventListener('submit',async event=>{
      event.preventDefault();if(!form.reportValidity())return;
      const values={};for(const input of form.elements){if(!input.name)continue;values[input.name]=input.type==='checkbox'?input.checked:input.type==='number'?Number(input.value):input.value;}
      if(values.user_recent>values.keep_recent){message('recordingSettingsMessage','تعداد نمایش به کاربران باید حداکثر برابر تعداد نگهداری باشد.',true);return;}
      const submit=form.querySelector('button[type=submit]');submit.disabled=true;
      try{await api({action:'settings',settings:values});message('recordingSettingsMessage','تنظیمات ذخیره شد؛ پاک‌سازی خودکار فایل‌های موقت مطابق تعداد جدید انجام می‌شود.');}
      catch(error){message('recordingSettingsMessage',error.message,true);}finally{submit.disabled=false;}
    });
  }
  if(archive){byId('recordingsRefresh').addEventListener('click',()=>refresh(true));refresh();timer=setInterval(()=>refresh(),10000);window.addEventListener('pagehide',()=>clearInterval(timer));}
})();
