(() => {
  const section = document.createElement('section');
  section.dir = 'rtl';
  section.id='studioTransferStatus';
  section.style.cssText = 'margin:18px auto;padding:16px;max-width:980px;border:1px solid #8bb7a9;border-radius:12px';
  const heading = document.createElement('h2');
  heading.textContent = 'وضعیت ضبط و ارسال';
  const audio = document.createElement('p');
  const video = document.createElement('p');
  const control = document.createElement('a');
  control.href = '/live/studio-control.php';
  control.textContent = 'مرکز کنترل پخش';
  section.append(heading, audio, video, control);
  const mount = document.getElementById('studioMonitoringMount');
  const chartSide = document.querySelector('.monitoring-chart-side');
  const networkFrame = chartSide && chartSide.querySelector('iframe');
  if (mount && networkFrame) {
    const styles = document.createElement('style');
    styles.textContent = `.studio-chart-tabs{display:flex;gap:8px;flex-wrap:wrap;margin-bottom:10px;padding:6px;border:1px solid var(--border);border-radius:14px;background:var(--card)}
      .studio-chart-tab{font:inherit;border:1px solid transparent;background:transparent;color:var(--muted);padding:10px 16px;border-radius:10px;cursor:pointer}
      .studio-chart-tab[aria-selected=true]{background:#10b9811c;border-color:#10b98155;color:#6ee7b7}
      .studio-chart-tab:focus-visible{outline:2px solid #38bdf8;outline-offset:2px}
      .studio-chart-frame[hidden]{display:none!important}.studio-chart-frame{height:calc(100vh - 200px);min-height:700px}`;
    document.head.append(styles);
    const tabs = document.createElement('div');
    tabs.className = 'studio-chart-tabs';tabs.role = 'tablist';tabs.setAttribute('aria-label','نمودارهای مانیتورینگ');
    const trafficFrame = document.createElement('iframe');
    trafficFrame.title = 'نمودار دریافت از فرستندهٔ ویندوز';trafficFrame.id='studioTrafficChart';
    trafficFrame.className='monitoring-chart-frame studio-chart-frame';trafficFrame.hidden=true;
    networkFrame.id='studioNetworkChart';networkFrame.classList.add('studio-chart-frame');
    const frames=[networkFrame,trafficFrame];
    const buttons=['نمودار شبکه','دریافت فرستنده'].map((text,index)=>{
      const button=document.createElement('button');button.type='button';button.role='tab';button.className='studio-chart-tab';button.id='studioChartTab'+index;
      button.textContent=text;button.setAttribute('aria-controls',frames[index].id);
      frames[index].setAttribute('aria-labelledby',button.id);frames[index].role='tabpanel';
      button.addEventListener('click',()=>select(index));tabs.append(button);return button;
    });
    function select(index) {
      buttons.forEach((button,i)=>{button.setAttribute('aria-selected',String(i===index));button.tabIndex=i===index?0:-1;frames[i].hidden=i!==index;});
      if(index===1 && !trafficFrame.getAttribute('src')) trafficFrame.src='/live/studio-traffic.php';
      trafficFrame.contentWindow?.postMessage({type:'studio-traffic-active',active:index===1},location.origin);
      try{sessionStorage.setItem('zrmm-monitor-chart-v2',String(index));}catch{}
    }
    tabs.addEventListener('keydown',event=>{
      if(!['ArrowLeft','ArrowRight','Home','End'].includes(event.key)) return;
      event.preventDefault();
      const current=buttons.findIndex(button=>button.getAttribute('aria-selected')==='true');
      const next=event.key==='Home'?0:event.key==='End'?1:1-current;select(next);buttons[next].focus();
    });
    trafficFrame.addEventListener('load',()=>trafficFrame.contentWindow?.postMessage(
      {type:'studio-traffic-active',active:!trafficFrame.hidden},location.origin));
    chartSide.prepend(tabs);chartSide.append(trafficFrame);
    let selected=1;try{selected=sessionStorage.getItem('zrmm-monitor-chart-v2')==='0'?0:1;}catch{}
    select(selected);
  }
  if (location.pathname.endsWith('/control.php') && !mount) return;
  const radar=new URLSearchParams(location.search).get('tab')==='radar';
  ((radar?null:mount) || document.querySelector('main') || document.body).append(section);
  if(radar)section.style.maxWidth='none';
  if (mount && location.pathname.endsWith('/control.php')) {
    const download = document.createElement('a');
    download.href = '/live/studio-download.php';
    download.textContent = 'دانلود نرم‌افزار ویندوز';
    download.style.cssText = 'display:inline-block;margin:12px;padding:7px 14px;background:#164b62;color:#fff;border-radius:8px;text-decoration:none';
    section.append(download);
  }
  const states = {recording:'فعال', uploading:'در حال ارسال', waiting:'در انتظار', stopped:'متوقف',
    paused:'مکث', error:'خطا', priority_audio:'اولویت صدا', offline:'آفلاین'};
  function display(label, track) {
    return label + ' · ضبط ' + (track.recording ? 'فعال' : 'غیرفعال') + ' · ارسال ' +
      (states[track.state] || '—') + ' · صف ' + track.queue + ' · آخرین دریافت ' +
      (track.last_received_age == null ? '—' : track.last_received_age + ' ثانیه پیش');
  }
  async function refresh() {
    if (document.hidden) return;
    try {
      const response = await fetch('/live/studio/api/status', {cache:'no-store'});
      if (!response.ok) throw new Error('status');
      const status = await response.json();
      window.dispatchEvent(new CustomEvent('studio:status',{detail:status}));
      audio.textContent = display('صدا', status.audio);
      video.textContent = display('تصویر', status.video) + (status.frozen ? ' · فریز' : '');
    } catch {
      window.dispatchEvent(new CustomEvent('studio:status',{detail:null}));
      audio.textContent = 'صدا · وضعیت در دسترس نیست';
      video.textContent = 'تصویر · وضعیت در دسترس نیست';
    }
  }
  refresh();
  setInterval(refresh, 5000);
})();
