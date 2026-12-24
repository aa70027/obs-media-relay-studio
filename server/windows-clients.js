(() => {
  if (window.zrmmWindowsSettingsLoaded) return;
  window.zrmmWindowsSettingsLoaded = true;
  const root = document.getElementById('windowsClientSettings'), media = document.getElementById('windowsMediaSettings');
  if (!root && !media) return;
  const byId = id => document.getElementById(id);
  const token = (root || media).dataset.csrf;
  let state, editors = {}, dirty = false;
  const clone = value => JSON.parse(JSON.stringify(value));
  const uid = () => [...crypto.getRandomValues(new Uint8Array(16))].map(n => n.toString(16).padStart(2,'0')).join('');
  async function api(payload) {
    const response = await fetch('/live/studio-client-settings.php', {method:payload?'POST':'GET', credentials:'same-origin', cache:'no-store',
      headers:payload?{'Content-Type':'application/json','X-CSRF-Token':token}:{}, body:payload?JSON.stringify(payload):undefined, signal:AbortSignal.timeout(12000)});
    const data = await response.json();
    if (!response.ok || data.error) throw new Error(data.error || 'دریافت اطلاعات ناموفق بود.');
    return data;
  }
  function message(id, text, error=false) {const node=byId(id);node.textContent=text;node.classList.toggle('error',error);}
  function input(parent, title, type, value, options) {
    const label=document.createElement('label');label.append(document.createTextNode(title));
    const field=document.createElement(type==='select'?'select':'input');
    if (type==='select') for(const option of options) {const o=document.createElement('option');o.value=String(option.value??option);o.textContent=String(option.label??option);field.append(o);}
    else field.type=type;
    if(type==='checkbox'||type==='radio') field.checked=!!value;else field.value=value??'';
    if(type==='password') field.autocomplete='new-password';
    label.append(field);parent.append(label);return field;
  }
  function listEditor(name, spec, value) {
    const box=document.createElement('section');box.className='windows-list-editor';
    const title=document.createElement('h3');title.textContent=spec.label;box.append(title);
    const rows=document.createElement('div');box.append(rows);
    const camera=spec.type==='cameras', records=clone(camera?value:value.Items), selected=camera?null:value.Selected;
    let active=selected;
    function render() {
      rows.replaceChildren();
      records.forEach((item,index)=>{
        const row=document.createElement('div');row.className='windows-list-row';
        const fields={};fields.Name=input(row,'نام','text',item.Name);
        if(camera) {
          fields.Url=input(row,'لینک عکس در شبکهٔ کلاینت','url',item.Url);
          fields.OriginalUrl=input(row,'لینک عکس اصلی در شبکهٔ سرور (اختیاری)','url',item.OriginalUrl);
          fields.Username=input(row,'نام کاربری دوربین','text',item.Username);
          fields.Password=input(row,'رمز دوربین','password',item.Password);
        } else {
          fields.Kind=input(row,'نوع سورس','select',item.Kind,[{value:'obs',label:'OBS'},{value:'network',label:'RTMP / RTSP'},{value:'device',label:'وب‌کم یا کپچر'},{value:'screen',label:'نمایشگر'}]);
          fields.Address=input(row,'لینک یا نام دستگاه در ویندوز','text',item.Address);
          fields.Preview=input(row,'پیش‌نمایش زنده','checkbox',item.Preview);
          const choose=input(row,'سورس جاری','radio',item.Id===active);choose.name='windowsSelectedSource';
          choose.addEventListener('change',()=>{active=item.Id;dirty=true;});
        }
        fields.Enabled=input(row,'فعال','checkbox',item.Enabled);
        for(const [key,field] of Object.entries(fields)) field.addEventListener('input',()=>{item[key]=field.type==='checkbox'?field.checked:field.value;dirty=true;});
        const remove=document.createElement('button');remove.type='button';remove.className='btn danger';remove.textContent='حذف';
        remove.addEventListener('click',()=>{records.splice(index,1);dirty=true;render();});row.append(remove);rows.append(row);
      });
    }
    const add=document.createElement('button');add.type='button';add.className='btn ghost';add.textContent=camera?'افزودن دوربین':'افزودن سورس';
    add.addEventListener('click',()=>{
      if(records.length>=(camera?16:24)) return;
      records.push(camera?{Id:uid(),Name:'',Url:'',OriginalUrl:'',Username:'',Password:'',Enabled:true}:
        {Id:uid(),Name:'',Kind:'network',Address:'',Enabled:true,Preview:true});dirty=true;render();
    });box.append(add);render();byId('windowsSettingFields').append(box);
    return ()=>camera?clone(records):{Items:clone(records),Selected:records.some(r=>r.Id===active&&r.Enabled)?active:records.find(r=>r.Enabled)?.Id||''};
  }
  function fill(values) {
    byId('windowsSettingFields').replaceChildren();editors={};
    for(const [name,spec] of Object.entries(state.schema)) {
      const value=values?.[name]??clone(spec.default);
      if(['sources','cameras'].includes(spec.type)) {editors[name]=listEditor(name,spec,value);continue;}
      const type=spec.type==='boolean'?'checkbox':spec.type==='integer'?'number':spec.type==='string'?'text':spec.type;
      const field=input(byId('windowsSettingFields'),spec.label,type,value,spec.options);
      if(spec.min!=null) field.min=spec.min;if(spec.max!=null) field.max=spec.max;if(spec.maxLength) field.maxLength=spec.maxLength;
      field.addEventListener('input',()=>dirty=true);
      editors[name]=()=>type==='checkbox'?field.checked:(spec.type==='integer'||typeof spec.default==='number')?Number(field.value):field.value;
    }
    dirty=false;
  }
  function updateClients() {
    const select=byId('windowsClientSelect'), previous=select.value;
    select.replaceChildren();
    for(const [id,client] of Object.entries(state.clients)) {
      const option=document.createElement('option');option.value=id;option.textContent=`${client.version||'ویندوز'} · ${id.slice(0,8)}`;select.append(option);
    }
    select.value=state.clients[previous]?previous:state.current_client;
    if(!select.value&&select.options.length) select.selectedIndex=0;
  }
  function modeChanged() {byId('windowsManagedFields').hidden=byId('windowsSettingsMode').value!=='server';}
  async function initialize() {
    try {
      state=await api();
      if(media) {byId('windowsRecordingSource').value=state.recording_source;byId('windowsCameraInterval').value=state.camera_interval_seconds;}
      if(!root) return;
      updateClients();byId('windowsSettingsMode').value=state.policy.mode;modeChanged();
      const client=state.clients[byId('windowsClientSelect').value];
      fill(state.policy.settings||client?.settings);
      message('windowsSettingsMessage','تنظیمات آماده است. تغییرات با دکمهٔ اعمال تنظیمات به کلاینت اعلام می‌شوند.');
    } catch(error) {message(root?'windowsSettingsMessage':'windowsMediaMessage',error.message,true);}
  }
  if(root) {
    byId('windowsSettingsMode').addEventListener('change',modeChanged);
    byId('windowsApplySettings').addEventListener('click',async()=>{
      const button=byId('windowsApplySettings');button.disabled=true;
      try {
        const mode=byId('windowsSettingsMode').value;
        state=await api({action:'apply',mode,settings:mode==='server'?Object.fromEntries(Object.entries(editors).map(([k,read])=>[k,read()])):null});
        dirty=false;message('windowsSettingsMessage',mode==='server'?'تنظیمات ذخیره و برای اعمال به کلاینت اعلام شد.':'تنظیمات در خود کلاینت قابل تغییر است.');
        const revision=state.policy.revision, target=byId('windowsClientSelect').value;
        if(mode==='server'&&target) {
          for(let attempt=0;attempt<15;attempt++) {
            await new Promise(resolve=>setTimeout(resolve,1000));const next=await api();const client=next.clients[target];
            if(client?.error) {message('windowsSettingsMessage','کلاینت: '+client.error,true);break;}
            if(client?.applied_revision===revision) {message('windowsSettingsMessage','تنظیمات در کلاینت دریافت و اعمال شد.');break;}
          }
        }
      } catch(error) {message('windowsSettingsMessage',error.message,true);}finally{button.disabled=false;}
    });
    byId('windowsReadSettings').addEventListener('click',async()=>{
      const button=byId('windowsReadSettings');button.disabled=true;
      try {
        const client=byId('windowsClientSelect').value;if(!client) throw new Error('ابتدا کلاینت ویندوزی را متصل کنید.');
        await api({action:'read',client_id:client});message('windowsSettingsMessage','در انتظار دریافت تنظیمات از کلاینت…');
        let received=false;
        for(let attempt=0;attempt<15;attempt++) {
          await new Promise(resolve=>setTimeout(resolve,1000));state=await api();const item=state.clients[client];
          if(item&&!item.read_request&&item.settings) {fill(item.settings);message('windowsSettingsMessage','تنظیمات از خود کلاینت خوانده شد.');received=true;break;}
        }
        if(!received) throw new Error('کلاینت پاسخ نداد؛ اتصال و نسخهٔ نرم‌افزار را بررسی کنید.');
      } catch(error) {message('windowsSettingsMessage',error.message,true);}finally{button.disabled=false;}
    });
  }
  if(media) byId('windowsSaveMedia').addEventListener('click',async()=>{
    const button=byId('windowsSaveMedia');button.disabled=true;
    try {state=await api({action:'media',recording_source:byId('windowsRecordingSource').value,camera_interval_seconds:Number(byId('windowsCameraInterval').value)});
      message('windowsMediaMessage','منبع ضبط و فاصلهٔ آماده‌سازی تصاویر ذخیره شد.');
    }catch(error){message('windowsMediaMessage',error.message,true);}finally{button.disabled=false;}
  });
  initialize();
})();
