# ZRMM Studio 1.3.2 — Real media timing and log management

Published 2026-12-05: [GitHub release](https://github.com/aa70027/obs-media-relay-studio/releases/tag/v1.3.2) and the administrator-only monitoring download on zrmm.ir. The 110,353,408-byte installer has SHA-256 `dbba26bfa91c75af5d36a5f6314f5b36ee20de8e74f1fc7d2f59be9eb7e65255`. The GitHub asset digest and a complete authenticated website download match. The new sender was installed and the origin deployed; the configured buffer remains 120 seconds.

## فارسی

- OBS بسته، هنگام اجرای فرستنده به‌صورت پس‌زمینه و کنار ساعت اجرا می‌شود. نمونهٔ باز دوباره اجرا نمی‌شود. در تنظیمات «دریافت از OBS»، اجرای خودکار را می‌توان خاموش کرد یا مسیر نصب سفارشی `obs64.exe` را وارد کرد. این قابلیت به فعال‌بودن WebSocket وابسته نیست. گزینهٔ رسمی `--minimize-to-tray` با پوشهٔ کاری خود OBS استفاده می‌شود؛ [مستندات OBS](https://obsproject.com/kb/launch-parameters).
- لاگ‌های معمولی، خطاهای جداگانه، خطاهای منتظر ارسال و گزارش شروع برنامه در `%LOCALAPPDATA%\ZRMM Studio\log` قرار می‌گیرند. سوابق نسخهٔ قبلی با شناسه‌های قبلی منتقل می‌شوند تا گزارش تکراری به سرور نرود. ظرفیت‌ها همچنان ۲۰۰۰ رویداد و ۵۰۰ خطا هستند. مسیر عیب‌یابی نصب‌کننده همچنان `%TEMP%\ZRMM-Studio-Setup.log` است تا خطای قبل از نصب هم قابل بررسی باشد.
- «پاک‌کردن سوابق» در بخش گزارش‌ها، سوابق محلی و خطاهای منتظر ارسال را خالی می‌کند. سوابق پاک‌شده پس از اجرای مجدد برنمی‌گردند. خطاهای قبلاً ذخیره‌شده در سرور حفظ می‌شوند.
- مدت هدف همچنان قابل تنظیم است. شرط حداقلِ اختلاف حذف شده است؛ مدت مثبت حتی کوتاه‌تر از هدف پذیرفته می‌شود. فقط اختلافِ بیشتر از سه برابر هدف رد می‌شود: مدت واقعی حداکثر چهار برابر هدف است؛ برای هدف ۵ ثانیه، مدت حداکثر ۲۰ ثانیه است. فایل صفرثانیه‌ای یا فاقد رسانهٔ سالم معتبر نیست.
- فرستنده زمان شروع و مدت واقعی را تا شش رقم اعشار در صف پایدار و درخواست آپلود نگه می‌دارد. زمان ورودی‌ها بر مبنای ساعت مشترک ضبط است و اختلاف ساعت فرستنده با سرور از پاسخ دقیق سرور اصلاح می‌شود. قطعهٔ ابتدایی هم با اندازه‌گیری رسانه حفظ می‌شود. دقت واقعی تابع زمان‌بندی فریم‌ها، کارت صدا و تأخیر تجهیزات است؛ تنظیم جبران تأخیر صدا همچنان موجود است.
- سرور با پروتکل زمان‌بندی نسخهٔ ۲، بخش لازم از هر فایل را برای هر بازهٔ خروجی برمی‌دارد. فایل ۶ ثانیه‌ای می‌تواند در دو خروجی استفاده شود و دو فایل کوتاه‌تر می‌توانند یک خروجی را پر کنند. سرعت پخش صدا برای هم‌اندازه‌کردن فایل‌ها تغییر نمی‌کند. مرزهای AAC برای پخش پیوسته حفظ می‌شوند.
- جای تصویر واقعاً نرسیده، آخرین فریم باقی می‌ماند و صدا ادامه دارد. وقتی تصویر تازه برسد، قسمت متناظر با زمان فعلی استفاده می‌شود. دنبالهٔ پخش‌نشدهٔ فایل دیررس قابل استفاده است؛ قسمت مربوط به زمان گذشته دوباره پخش نمی‌شود.
- کیفیت‌های HLS مستقیماً از فایل فشردهٔ ورودی ساخته می‌شوند. تعداد رشته‌های رمزگشایی و فیلترها با CPU سرور و سقف مشخص انتخاب می‌شود؛ کیفیت‌ها، بیت‌ریت‌ها و بافر تنظیم‌شده حفظ شده‌اند. پس از عقب‌افتادن شدید پردازش یا راه‌اندازی مجدد، خروجی به مهلت پخش زنده برمی‌گردد و مرز جدید در HLS اعلام می‌شود.
- `ffprobe.exe` برای اندازه‌گیری قطعهٔ ابتدایی به نصب‌کننده اضافه شده است. اندازهٔ بستهٔ جدید حدود ۱۱۰ مگابایت است. هنگام ارتقای دستی سرور، `timeline.py` هم باید کنار `studio.py` نصب شود؛ نصب‌کنندهٔ سرور این وابستگی را کپی می‌کند. فرستندهٔ جدید به سرور جدید نیاز دارد؛ سرور جدید فرستنده‌های قدیمی را نیز می‌پذیرد.

## English

OBS can launch minimized to the tray at sender startup without requiring WebSocket control. Its executable path and automatic launch are configurable. Existing instances are reused. Logs migrate into the `log` subfolder with retained IDs, pending reports and retention limits. Clear History durably clears local history and pending reports while retaining server records.

Input validation accepts any positive media duration up to four times the target: the allowed positive deviation is three times the target, with no minimum deviation limit. For a five-second target, a twenty-second input is accepted. Actual start and duration are persisted and uploaded as decimal seconds using timing protocol 2. The origin joins overlapping media intervals into regular output slots, retains unplayed tails, fills genuinely missing video with the last frame and resumes at the matching current audio time. Timed audio is not stretched. Frame/sample timing and independent device latency still limit physical precision.

Direct rendition encoding, bounded CPU-scaled decoding/filter threads and parallel final-frame extraction keep 1080p processing practical without an intermediate video encode or changing the configured bitrates. A worker that is over thirty seconds behind its buffered deadline resumes near that deadline with an HLS discontinuity rather than remaining minutes behind live.

## العربية

يمكن تشغيل OBS في الخلفية عند بدء البرنامج دون اشتراط WebSocket، مع مسار قابل للتعديل ومنع النسخ المكررة. تُنقل السجلات السابقة إلى مجلد `log` مع الاحتفاظ بهوياتها وحدودها، ويتيح زر مسح السجل حذف السجلات المحلية والتقارير المنتظرة دون حذف سجلات الخادم.

يُقبل أي مقطع سليم بمدة موجبة حتى أربعة أضعاف المدة المستهدفة؛ أي إن الزيادة المسموحة ثلاثة أضعاف الهدف، دون حد لاختلاف المدة الأقصر. تُرسل أزمنة البداية والمدد الفعلية ويجمع الخادم الأجزاء المتداخلة في خرج منتظم دون تغيير سرعة الصوت. تُحفظ الأجزاء غير المعروضة وتُجمّد آخر صورة فقط عند غياب الصورة الفعلي، ثم تُستأنف الصورة في الموضع المتزامن مع الصوت الحالي.

## Validation

- Windows build: three-language application and installer construction, fixed settings footer, native Windows 8-compatible setup launcher, damaged-package rejection and signed updates.
- Windows duration/queue check: 0.01, 0.25, 4, 5, 6, 15 and 20 seconds accepted at target 5; over-limit, zero, negative and non-finite durations rejected; exact decimal start/duration survive queue handoff.
- Windows logs: 2000 events / 500 errors, redaction, durable acknowledgments, clear-and-restart and migration from the old layout without losing pending errors.
- Real RTMP capture: unchanged mode retains identical decoded frames; 1080p capture and upload acknowledge both tracks; preview works before sending.
- Real FFmpeg origin tests on Windows and the production Linux host: 4/6-second video with 6/4-second audio, correct picture switch inside an output slot, retained tails, fixed five-second outputs, continuous AAC/video packet timing during freeze, recovery and partial late-file seeking. HTTP validation tests cover the duration boundary, NaN and infinity. Old fixed-slot senders pass the existing origin tests.

The final steady live phase lasted over six minutes: 81 audio segments totaling 404.971 seconds and 81 video segments totaling 406 seconds were acknowledged with no interval gaps or newly reported errors. Accepted video durations ranged from 4 to 6.44 seconds. A full 300-second public HTTPS HLS interval was decoded without errors or unexpected discontinuities; audio packet steps were 0.021333–0.021334 seconds and video steps 0.04 seconds. Audio was non-silent. The browser played 1920×1080 with sound enabled for more than two minutes. OBS launched automatically from a closed state; start and stop web commands completed. Test sending was stopped afterwards and OBS remains running in the background. [Sanitized results](validation/windows-1.3.2-live.json).
