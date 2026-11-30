(() => {
  const byId = id => document.getElementById(id);
  const chart = byId('trafficChart'), wrap = byId('trafficChartWrap'), tooltip = byId('trafficTooltip');
  const windowSelect = byId('trafficWindow'), legend = byId('trafficLegend');
  const names = {audio:'صدا', video:'تصویر', total:'مجموع'};
  const colors = {audio:'#16a34a', video:'#2563eb', total:'#ffffff'};
  const visible = {audio:true, video:true, total:true};
  const format = (value, digits=1) => Number(value || 0).toLocaleString('fa-IR', {maximumFractionDigits:digits});
  const clock = stamp => new Date(stamp * 1000).toLocaleTimeString('fa-IR', {timeZone:'Asia/Tehran',hour12:false});
  let payload, busy = false, timer, active = true;
  const width=960, height=320, padding={top:24,right:24,bottom:36,left:56};
  const x = (index, count) => padding.left + (width-padding.left-padding.right) * index / Math.max(1,count-1);
  const number = (value, unit) => value == null ? '—' : format(value) + ' ' + unit;
  function points() {
    return (payload?.points || []).map(item => ({...item, total:item.audio == null || item.video == null ? null : item.audio+item.video}));
  }
  function render() {
    const items = points(), keys = Object.keys(visible).filter(key=>visible[key]);
    const max = Math.max(1000,...items.flatMap(item=>keys.map(key=>item[key] || 0))) / 1000;
    const y = value => padding.top+(height-padding.top-padding.bottom)*(1-value/1000/max);
    let output = '';
    for(let i=0;i<5;i++) {
      const value=max*i/4, yy=y(value*1000);
      output+=`<line x1="56" y1="${yy}" x2="936" y2="${yy}" stroke="rgba(148,163,184,.22)"/><text x="46" y="${yy+4}" text-anchor="end" fill="#94a3b8" font-size="12">${format(value)}</text>`;
    }
    output+='<path d="M56 24V284H936" fill="none" stroke="rgba(100,116,139,.55)" stroke-width="1.2"/>';
    for(const key of keys) {
      let path='', previous=false;
      items.forEach((item,index)=>{
        if(item[key] == null) {previous=false;return;}
        path+=(previous?'L':'M')+x(index,items.length).toFixed(2)+' '+y(item[key]).toFixed(2)+' ';
        previous=true;
      });
      output+=`<path d="${path}" fill="none" stroke="${colors[key]}" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"/>`;
    }
    for(let i=0;i<6;i++) {
      const index=Math.round((items.length-1)*i/5), item=items[index];
      if(item) output+=`<text x="${x(index,items.length)}" y="310" text-anchor="${i===0?'start':i===5?'end':'middle'}" fill="#94a3b8" font-size="11">${clock(item.time)}</text>`;
    }
    chart.innerHTML=output;
    const known=items.filter(item=>item.total!=null), latest=items.at(-1), total=known.reduce((sum,item)=>sum+item.total,0);
    byId('trafficRate').textContent=number(latest?.total == null ? null : latest.total/1000,'KB/s');
    byId('trafficMean').textContent=number(known.length ? total/known.length/1000 : null,'KB/s');
    byId('trafficPeak').textContent=number(known.length ? Math.max(...known.map(item=>item.total))/1000 : null,'KB/s');
    byId('trafficVolume').textContent='حجم بازه: '+number(total/1000000,'MB');
    byId('trafficTracks').replaceChildren(...['audio','video'].map(track=>{
      const info=payload.tracks[track], row=document.createElement('tr');
      const values=[names[track],number(latest?.[track] == null ? null : latest[track]/1000,''),
        number(info.encoded_bps == null ? null : info.encoded_bps/1000,''),
        number(info.last_segment_bytes == null ? null : info.last_segment_bytes/1000,''),
        number(info.last_segment_duration,'ثانیه'),number(payload.status?.[track]?.queue,'قطعه')];
      for(const value of values) {const cell=document.createElement('td');cell.textContent=value;row.append(cell);}
      return row;
    }));
    const connected=payload.status?.connected;
    byId('trafficStatus').textContent=(connected?'فرستنده متصل است':'فرستنده در حال حاضر متصل نیست')+' · به‌روزرسانی هر ثانیه · '+clock(payload.server_time);
    const notices=[];
    if(items.some(item=>item.total==null)) notices.push('بخش‌های بدون داده مربوط به قبل از شروع ثبت یا وقفهٔ سرویس هستند؛ مقدار صفر فرض نشده‌اند.');
    if(!payload.persisted) notices.push('ذخیرهٔ تاریخچه موقتاً دچار خطا شده؛ نمایش زنده ادامه دارد.');
    byId('trafficNotice').textContent=notices.join(' ');
  }
  Object.keys(visible).forEach(key=>{
    const button=document.createElement('button');button.type='button';button.className='dev-chart-toggle';button.setAttribute('aria-pressed','true');
    const dot=document.createElement('i');dot.style.background=colors[key];button.append(dot,document.createTextNode(names[key]));
    button.addEventListener('click',()=>{visible[key]=!visible[key];button.setAttribute('aria-pressed',String(visible[key]));if(payload) render();});legend.append(button);
  });
  chart.addEventListener('pointermove',event=>{
    const items=points();if(!items.length) return;
    const rect=chart.getBoundingClientRect(), position=(event.clientX-rect.left)/rect.width*width;
    const index=Math.max(0,Math.min(items.length-1,Math.round((position-padding.left)/(width-padding.left-padding.right)*(items.length-1))));
    const item=items[index];tooltip.replaceChildren();
    const title=document.createElement('strong');title.textContent=clock(item.time)+' · KB/s';tooltip.append(title);
    for(const key of Object.keys(visible).filter(key=>visible[key])) {
      const row=document.createElement('div'), label=document.createElement('span'), dot=document.createElement('i'), value=document.createElement('b');
      dot.style.background=colors[key];label.append(dot,document.createTextNode(names[key]));value.dir='ltr';value.textContent=number(item[key]==null?null:item[key]/1000,'');row.append(label,value);tooltip.append(row);
    }
    tooltip.hidden=false;
    tooltip.style.left=Math.max(8,Math.min(rect.width-tooltip.offsetWidth-8,event.clientX-rect.left+12))+'px';
    tooltip.style.top=Math.max(8,Math.min(rect.height-tooltip.offsetHeight-8,event.clientY-rect.top+12))+'px';
  });
  chart.addEventListener('pointerleave',()=>tooltip.hidden=true);
  async function refresh() {
    clearTimeout(timer);
    if(busy) return;
    if(document.hidden || !active) {timer=setTimeout(refresh,1000);return;}
    busy=true;
    try {
      const response=await fetch('/live/studio-traffic.php?data=1&seconds='+windowSelect.value,{cache:'no-store',credentials:'same-origin',signal:AbortSignal.timeout(5000)});
      if(!response.ok) throw new Error('request');
      payload=await response.json();render();
    } catch {byId('trafficStatus').textContent='ارتباط با نمودار قطع شد؛ تلاش مجدد…';}
    finally {busy=false;timer=setTimeout(refresh,1000);}
  }
  windowSelect.addEventListener('change',refresh);
  document.addEventListener('visibilitychange',()=>{if(!document.hidden) refresh();});
  window.addEventListener('message',event=>{
    if(event.origin!==location.origin || event.source!==window.parent || event.data?.type!=='studio-traffic-active') return;
    active=event.data.active===true;if(active) refresh();
  });
  refresh();
})();
