(() => {
  const audio = document.querySelector('audio');
  if (!audio) return;
  audio.controls = false;
  const player = document.createElement('section');
  player.className = 'studio-radio-player';
  player.innerHTML = `<div class="sr-heading"><span class="sr-live">رادیو زنده</span><span id="srState" role="status">آمادهٔ پخش</span></div>
    <div class="sr-timeline"><input id="srSeek" type="range" min="0" max="1000" value="1000" disabled aria-label="جلو و عقب بردن صدا">
    <div class="sr-times"><span id="srPosition">00:00</span><span id="srDuration">00:00</span></div></div>
    <div class="sr-controls"><button id="srBack" type="button" aria-label="۱۵ ثانیه عقب">۱۵ ↶</button>
    <button id="srPlay" class="sr-play" type="button" aria-label="پخش">▶</button>
    <button id="srForward" type="button" aria-label="۱۵ ثانیه جلو">↷ ۱۵</button>
    <button id="srLive" type="button">بازگشت به زنده</button>
    <label class="sr-volume">صدا <input id="srVolume" type="range" min="0" max="1" step="0.01" value="1" aria-label="بلندی صدای پخش"></label></div>`;
  audio.insertAdjacentElement('afterend', player);
  document.querySelectorAll('[data-seek-seconds]').forEach(button => button.style.display = 'none');
  const seek = player.querySelector('#srSeek');
  const play = player.querySelector('#srPlay');
  const state = player.querySelector('#srState');
  let dragging = false;
  function bounds() {
    return audio.seekable.length ? [audio.seekable.start(0), audio.seekable.end(audio.seekable.length - 1)] : [0, 0];
  }
  function clock(seconds) {
    const total = Math.max(0, Math.floor(seconds));
    return (total >= 3600 ? Math.floor(total / 3600) + ':' : '') +
      String(Math.floor(total / 60) % 60).padStart(2, '0') + ':' + String(total % 60).padStart(2, '0');
  }
  function jump(target) {
    const [start, end] = bounds();
    if (end > start) audio.currentTime = Math.min(Math.max(start, target), Math.max(start, end - 0.3));
  }
  function update() {
    const [start, end] = bounds();
    seek.disabled = end <= start;
    if (!dragging) seek.value = end > start ? Math.max(0, Math.min(1000, (audio.currentTime - start) / (end - start) * 1000)) : 0;
    player.querySelector('#srPosition').textContent = clock(audio.currentTime - start);
    player.querySelector('#srDuration').textContent = clock(end - start);
    play.textContent = audio.paused ? '▶' : '❚❚';
    play.setAttribute('aria-label', audio.paused ? 'پخش' : 'مکث');
  }
  play.addEventListener('click', async () => {
    if (!audio.paused) { audio.pause(); return; }
    try { await audio.play(); state.textContent = 'در حال پخش'; }
    catch { state.textContent = 'در انتظار دریافت صدا؛ چند لحظه بعد پخش را بزنید.'; }
  });
  player.querySelector('#srBack').addEventListener('click', () => jump(audio.currentTime - 15));
  player.querySelector('#srForward').addEventListener('click', () => jump(audio.currentTime + 15));
  player.querySelector('#srLive').addEventListener('click', () => { jump(bounds()[1] - 3); audio.play().catch(() => {}); });
  player.querySelector('#srVolume').addEventListener('input', event => audio.volume = Number(event.target.value));
  seek.addEventListener('input', () => {
    dragging = true;
    const [start, end] = bounds();
    player.querySelector('#srPosition').textContent = clock(Number(seek.value) / 1000 * (end - start));
  });
  seek.addEventListener('change', () => {
    const [start, end] = bounds();
    jump(start + Number(seek.value) / 1000 * (end - start));
    dragging = false;
  });
  for (const event of ['timeupdate', 'progress', 'loadedmetadata', 'play', 'pause']) audio.addEventListener(event, update);
  audio.addEventListener('waiting', () => state.textContent = 'در حال دریافت صدا…');
  audio.addEventListener('playing', () => state.textContent = 'در حال پخش');
  audio.addEventListener('pause', () => state.textContent = 'مکث');
  audio.addEventListener('error', () => state.textContent = 'دریافت صدا دچار خطا شد.');
  setInterval(update, 1000);

  const lastAudioLabel = document.getElementById('lastUploadLabel');
  if (lastAudioLabel) lastAudioLabel.textContent = 'آخرین فایل صوتی';
  const lastAudio = document.getElementById('lastUploadService');
  let videoCard;
  if (lastAudio) {
    videoCard = lastAudio.cloneNode(true);
    videoCard.id = 'lastVideoUploadService';
    videoCard.querySelectorAll('[id]').forEach(element => element.removeAttribute('id'));
    const label = videoCard.querySelector('.label') || videoCard.firstElementChild;
    if (label) label.textContent = 'آخرین فایل تصویری';
    lastAudio.insertAdjacentElement('afterend', videoCard);
  }
  async function videoAge() {
    if (!videoCard) return;
    try {
      const response = await fetch('/live/studio/api/status', {cache:'no-store'});
      const data = await response.json();
      const age = data.video.last_received_age;
      const value = videoCard.querySelector('.value') || videoCard.lastElementChild;
      value.textContent = age == null ? 'فایلی نرسیده' : age + ' ثانیه پیش';
      videoCard.title = data.video.last_received ? new Date(data.video.last_received * 1000).toLocaleString('fa-IR') : '';
      videoCard.classList.remove('unknown', 'upload-ok', 'upload-alert');
      videoCard.classList.add(age != null && age < 15 ? 'upload-ok' : 'upload-alert');
    } catch {}
  }
  videoAge();
  setInterval(videoAge, 5000);

  async function command(action, startButton, stopButton) {
    const output = document.getElementById('radioControlMessage');
    startButton.disabled = stopButton.disabled = true;
    if (output) { output.textContent = 'در حال ارسال فرمان به برنامهٔ ویندوز…'; output.classList.remove('error'); }
    try {
      const form = new FormData();
      form.append('action', action);
      form.append('csrf', document.querySelector('meta[name="studio-radio-csrf"]').content);
      const response = await fetch('radio-control-api.php', {method:'POST', body:form, credentials:'same-origin', cache:'no-store'});
      const data = await response.json();
      if (!response.ok || !data.ok) throw new Error(data.message || 'ارسال فرمان ناموفق بود.');
      for (let attempt = 0; attempt < 20; attempt++) {
        await new Promise(resolve => setTimeout(resolve, 1000));
        const status = await fetch('radio-control-api.php?id=' + data.id, {cache:'no-store', credentials:'same-origin'}).then(result => result.json());
        if (status.state === 'done') { if (output) output.textContent = status.result || 'فرمان اجرا شد.'; return; }
        if (['failed','expired','superseded'].includes(status.state)) throw new Error(status.result || 'فرمان اجرا نشد یا منقضی شد.');
      }
      if (output) output.textContent = 'فرمان ثبت شده و در انتظار پاسخ برنامهٔ ویندوز است.';
    } catch (error) {
      if (output) { output.textContent = error.message; output.classList.add('error'); }
    } finally { startButton.disabled = stopButton.disabled = false; }
  }
  const oldStart = document.getElementById('radioStartService');
  const oldStop = document.getElementById('radioStopService');
  if (oldStart && oldStop) {
    const start = oldStart.cloneNode(true), stop = oldStop.cloneNode(true);
    oldStart.replaceWith(start); oldStop.replaceWith(stop);
    start.addEventListener('click', () => command('start', start, stop));
    stop.addEventListener('click', () => command('stop', start, stop));
  }
})();
