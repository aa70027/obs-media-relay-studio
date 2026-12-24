const studioBase = new URL(document.documentElement.dataset.studioBase || './', location.href);
const video = document.getElementById('video');
const quality = document.getElementById('quality');
const message = document.getElementById('message');
const current = document.getElementById('current');
let hlsUrl;
const vlc = document.getElementById('vlc');
let linkDay = '';
let linkTimer;
async function refreshLink() {
  const response = await fetch(new URL('api/playback', studioBase), {cache:'no-store'});
  if (!response.ok) throw new Error('playback');
  const data = await response.json();
  const changed = linkDay && linkDay !== data.day;
  linkDay = data.day;
  hlsUrl = new URL(data.url, studioBase);
  vlc.value = hlsUrl.href;
  document.getElementById('linkExpiry').textContent = 'اعتبار پیوند VLC تا پایان امروز به وقت تهران';
  clearTimeout(linkTimer);
  linkTimer = setTimeout(() => refreshLink().catch(() => {}), Math.max(1000, (data.expires_at - data.server_time) * 1000 + 100));
  if (changed && engine) {
    const playing = !video.paused;
    engine.loadSource(hlsUrl.href);
    if (playing) video.play().catch(() => {});
  } else if (changed && started && !engine) video.src = hlsUrl.href;
}
document.getElementById('copy').addEventListener('click', async (event) => {
  vlc.select();
  try {
    await navigator.clipboard.writeText(vlc.value);
    event.target.textContent = 'کپی شد';
  } catch {
    event.target.textContent = 'پیوند انتخاب شد';
  }
});

let engine;
let started = false;
let lastRecovery = 0;
function connect() {
  if (window.Hls && Hls.isSupported()) {
    engine = new Hls({liveSyncDurationCount: 2, maxBufferLength: 35});
    engine.on(Hls.Events.MANIFEST_PARSED, (_, data) => {
      quality.length = 1;
      data.levels.forEach((level, index) => quality.add(new Option(level.height + 'p', index)));
    });
    engine.on(Hls.Events.LEVEL_SWITCHED, (_, data) => {
      current.textContent = (engine.levels[data.level]?.height || '') + 'p';
    });
    engine.on(Hls.Events.ERROR, (_, data) => {
      if (!data.fatal) return;
      message.textContent = 'اختلال در دریافت پخش. در حال تلاش مجدد…';
      if (Date.now() - lastRecovery < 3500) return;
      lastRecovery = Date.now();
      setTimeout(() => {
        if (data.type === Hls.ErrorTypes.MEDIA_ERROR) engine.recoverMediaError();
        else engine.startLoad(-1);
      }, 3500);
    });
    engine.loadSource(hlsUrl.href);
    engine.attachMedia(video);
  } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
    video.src = hlsUrl.href;
    quality.disabled = true;
  } else {
    message.textContent = 'برای پخش از پیوند VLC استفاده کنید.';
  }
}
quality.addEventListener('change', () => {
  if (engine) engine.nextLevel = Number(quality.value);
});
document.getElementById('live').addEventListener('click', () => {
  const edge = engine?.liveSyncPosition;
  if (Number.isFinite(edge)) video.currentTime = edge;
  else if (video.seekable.length) video.currentTime = video.seekable.end(video.seekable.length - 1) - 2;
  video.play().catch(() => {});
});
async function status() {
  try {
    const response = await fetch(new URL('api/status', studioBase), {cache: 'no-store'});
    if (!response.ok) throw new Error('status');
    const data = await response.json();
    if (data.video_enabled === false) {
      message.textContent = 'پخش تصویری غیرفعال است';
      return;
    }
    if (!data.published_at) {
      message.textContent = 'در انتظار اولین قطعهٔ پخش زنده';
      return;
    }
    if (!hlsUrl) await refreshLink();
    if (!started) { started = true; connect(); }
    message.textContent = !data.publishing ? 'در انتظار قطعه‌های تازه' :
      data.frozen ? 'صدا در پخش است · در انتظار تصویر تازه' : 'پخش زنده';
  } catch {
    message.textContent = 'ارتباط با سرویس پخش برقرار نیست';
  }
}
status();
setInterval(status, 5000);
refreshLink().catch(() => {});
setInterval(() => refreshLink().catch(() => {}), 30000);
