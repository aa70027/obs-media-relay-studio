"""Switch only the General input snapshot to the Windows main input preview."""
from pathlib import Path
import sys

p=Path(sys.argv[1])/'live/control.php'
raw=p.read_bytes();newline='\r\n' if b'\r\n' in raw else '\n'
s=raw.decode('utf-8-sig').replace('\r\n','\n')
if 'id="deviceSnapshotStatus"' not in s:
    marker='<a id="deviceSnapshotLink" href="snapshot.php?ts='
    if s.count(marker)!=1: raise RuntimeError('General snapshot link marker missing')
    s=s.replace(marker,'<a id="deviceSnapshotLink" href="input-preview.php?ts=',1)
    marker='<img id="deviceSnapshot" src="camera-current-image.php?ts='
    if s.count(marker)!=1: raise RuntimeError('General snapshot image marker missing')
    s=s.replace(marker,'<img id="deviceSnapshot" src="input-preview.php?ts=',1)
    marker='alt="تصویر دستگاه" class="snapshot-img">\n                </a>'
    if s.count(marker)!=1: raise RuntimeError('General snapshot description marker missing')
    s=s.replace(marker,marker+'\n                <p id="deviceSnapshotStatus" class="hint">پیش‌نمایش ورودی نرم‌افزار ویندوزی؛ دریافت کم‌حجم هنگام درخواست صفحه</p>',1)
    marker='''        setInterval(() => {
            if (document.hidden) return;
            const ts = Date.now();
            snapshot.src = `camera-current-image.php?ts=${ts}`;'''
    replacement='''        let inputPreviewBusy = false;
        const inputPreviewStatus = document.getElementById('deviceSnapshotStatus');
        snapshot.addEventListener('load', () => {
            inputPreviewBusy = false;
            if (inputPreviewStatus) inputPreviewStatus.textContent = 'پیش‌نمایش ورودی نرم‌افزار ویندوزی — عکس حداکثر ۳۰ کیلوبایت';
        });
        snapshot.addEventListener('error', () => {
            inputPreviewBusy = false;
            if (inputPreviewStatus) inputPreviewStatus.textContent = 'پیش‌نمایش آماده نیست؛ کلاینت را آپدیت کنید و پیش‌نمایش زندهٔ سورس انتخاب‌شده را فعال کنید.';
        });
        setInterval(() => {
            if (document.hidden || inputPreviewBusy) return;
            inputPreviewBusy = true;
            const ts = Date.now();
            snapshot.src = `input-preview.php?ts=${ts}`;'''
    if s.count(marker)!=1: raise RuntimeError('General snapshot refresh marker missing')
    s=s.replace(marker,replacement,1)
    marker='snapshotLink.href = `snapshot.php?ts=${ts}`;'
    if s.count(marker)!=1: raise RuntimeError('General snapshot refreshed link marker missing')
    s=s.replace(marker,'snapshotLink.href = `input-preview.php?ts=${ts}`;',1)
    updated=s.replace('\n',newline).encode('utf-8')
    if raw.startswith(b'\xef\xbb\xbf'): updated=b'\xef\xbb\xbf'+updated
    p.write_bytes(updated)
