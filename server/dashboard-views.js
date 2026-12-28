(() => {
  'use strict';
  const tab=new URLSearchParams(location.search).get('tab');
  if(!['radar','credit'].includes(tab))return;
  const board=document.querySelector(tab==='radar'?'.radar-card-flow':'.credit-cards-layout');if(!board)return;
  const make=(tag,text='',cls='')=>{const e=document.createElement(tag);e.textContent=text;e.className=cls;return e;};
  const bar=make('div','','dashboard-view-bar'),heading=make('div'),choices=make('div','','dashboard-view-choices');
  heading.append(make('strong',tab==='radar'?'نمای رصد':'نمای اعتبار'),make('small','نمایش وضعیت‌ها به صورت کاشی یا جدول'));
  bar.append(heading,choices);board.before(bar);
  const panel=make('div','','dashboard-table-panel');panel.hidden=true;board.after(panel);
  const table=make('table','','dashboard-table'),thead=make('thead'),headers=make('tr'),tbody=make('tbody');
  for(const title of (tab==='radar'?['مقصد / وضعیت','نتیجه','جزئیات وضعیت','عملیات']:['سرویس','وضعیت','ماندهٔ اعتبار و حجم','عملیات']))headers.append(make('th',title));
  thead.append(headers);table.append(thead,tbody);panel.append(table);
  let mode='tiles',timer,lastSignature='';
  const icons={tiles:'<rect x="3" y="3" width="7" height="7" rx="2"/><rect x="14" y="3" width="7" height="7" rx="2"/><rect x="3" y="14" width="7" height="7" rx="2"/><rect x="14" y="14" width="7" height="7" rx="2"/>',table:'<rect x="3" y="3" width="18" height="18" rx="2"/><path d="M3 9h18M3 15h18M9 3v18"/>'};
  const buttons={};for(const [key,label]of [['tiles','کاشی'],['table','جدولی']]){const b=make('button');b.type='button';b.innerHTML='<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" aria-hidden="true">'+icons[key]+'</svg>';b.append(make('span',label));b.title=label;b.setAttribute('aria-label','نمای '+label);b.addEventListener('click',()=>select(key));choices.append(b);buttons[key]=b;}
  function select(key){mode=key;board.hidden=mode==='table';panel.hidden=mode!=='table';for(const [k,b]of Object.entries(buttons))b.setAttribute('aria-pressed',String(k===mode));try{localStorage.setItem('zrmm-view-'+tab,mode);}catch{}if(mode==='table')render();}
  const text=node=>node?.textContent?.replace(/\s+/g,' ').trim()||'';
  function render(){
    if(mode!=='table')return;
    const cards=[...board.querySelectorAll(tab==='radar'?'.radar-tile,.studio-status-card':'.credit-account-card')].filter(c=>!c.hidden);
    const records=cards.map(card=>{
      const title=text(card.querySelector('h2,h3,small'))||'وضعیت';let state='',tone='neutral',metrics=[];
      if(tab==='radar'){
        tone=card.classList.contains('radar-ok')||card.classList.contains('healthy')?'ok':card.classList.contains('radar-warning')?'warning':card.classList.contains('radar-danger')?'danger':card.classList.contains('radar-down')?'down':'danger';
        state=text(card.querySelector('[id$="Status"],.meta,strong'))||({ok:'فعال',warning:'هشدار',danger:'نیازمند بررسی',down:'قطع'}[tone]);
        metrics=[...card.querySelectorAll('dl>div,.history>span')].map(text);if(!metrics.length)metrics=[text(card.querySelector('.meta'))||text(card.querySelector('strong'))];
      }else{
        const alert=card.querySelector('.alert-danger');state=alert?'نیازمند بررسی':card.querySelector('.tci-login-card')?'نیاز به ورود':'اعتبار سرویس';tone=alert?'danger':card.querySelector('.tci-login-card')?'warning':'ok';
        metrics=[...card.querySelectorAll('.tci-credit-value')].filter(n=>!n.closest('.tci-credit-grid')||getComputedStyle(n.parentElement.parentElement).display!=='none').map(text);
        if(!metrics.length)metrics=[...card.querySelectorAll('.credit-placeholder,.hint')].slice(0,4).map(text);
      }return {card,title,state,tone,metrics};
    });
    const signature=JSON.stringify(records.map(({title,state,tone,metrics})=>({title,state,tone,metrics})));if(signature===lastSignature)return;lastSignature=signature;
    tbody.replaceChildren();for(const r of records){const tr=make('tr'),name=make('td'),result=make('td'),details=make('td'),actions=make('td');name.append(make('strong',r.title));result.append(make('span',r.state,'dashboard-state '+r.tone));const chips=make('div','','dashboard-metrics');for(const m of r.metrics.filter(Boolean))chips.append(make('span',m));details.append(chips);const b=make('button','↗','dashboard-detail');b.type='button';b.title='مشاهدهٔ جزئیات '+r.title;b.setAttribute('aria-label',b.title);b.addEventListener('click',()=>{select('tiles');r.card.scrollIntoView({behavior:'smooth',block:'center'});r.card.classList.add('dashboard-highlight');setTimeout(()=>r.card.classList.remove('dashboard-highlight'),1800);if(r.card.matches('button'))r.card.click();});actions.append(b);tr.append(name,result,details,actions);tbody.append(tr);}
    if(!records.length){const tr=make('tr'),td=make('td','مورد فعالی برای نمایش وجود ندارد.');td.colSpan=4;tr.append(td);tbody.append(tr);}
  }
  const observer=new MutationObserver(()=>{clearTimeout(timer);timer=setTimeout(render,180);});observer.observe(board,{subtree:true,childList:true,characterData:true,attributes:true,attributeFilter:['class','hidden']});
  window.addEventListener('pagehide',()=>{observer.disconnect();clearTimeout(timer);});
  let initial='tiles';try{initial=localStorage.getItem('zrmm-view-'+tab)==='table'?'table':'tiles';}catch{}select(initial);
})();
