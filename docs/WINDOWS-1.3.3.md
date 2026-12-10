# ZRMM Studio 1.3.3 — Reliable audio and upload diagnostics

## فارسی

خطای «مدت واقعی 22.656؛ مدت تنظیم‌شده 5» در نسخهٔ ۱.۳.۲ ناشی از سقف ۲۰ ثانیه بود: اختلاف بیشتر حداکثر سه برابر هدف بود. لاگ قبلی اطلاعات کافی برای تعیین علت دقیق ساخته‌شدن فایل ۲۲ ثانیه‌ای نداشت. قطعه‌بندی بر مبنای ساعت و وقفهٔ ورودی یا زمان‌بندی سیستم می‌توانند مدت واقعی را از هدف دور کنند. آپلود هم به مهلت ثابت ۱۶ ثانیه وابسته بود و علت فنی دقیق در پیام عمومی پنهان می‌ماند.

- قطعه‌بندی صدا بر مبنای مدت رسانه انجام می‌شود. مدت مثبت صوتی به‌خاطر سقف ویدئو رد نمی‌شود. فایل بلند، از جمله ۲۲٫۶۵۶ ثانیه، بدون فشرده‌سازی مجدد به قطعه‌های کوچک‌تر تبدیل می‌شود. اگر تبدیل موفق نشود، اصل فایل حفظ و خطا ثبت می‌شود. سقف مدت ویدئو همچنان چهار برابر هدف است.
- فایل صوتی محلی تا تأیید مثبت سرور حفظ می‌شود. پایان مهلت پخش زنده باعث حذف صدا نمی‌شود؛ فایل به `Queue/audio-archive` می‌رود و برای ارسال معوق تلاش می‌شود. صدای زنده اولویت اول، صدای معوق اولویت بعدی و تصویر اولویت بعد از آن است. تعداد فایل‌های صوتی معوق روی صفحهٔ اصلی دیده می‌شود و خطای آن‌ها در وضعیت و اعلان‌ها نمایش داده می‌شود.
- سرور صدای دیررس را در `/var/lib/zrmm-studio/audio-archive` با ثبت پایدار و تشخیص درخواست تکراری ذخیره می‌کند. این صدا دوباره در زمان گذشتهٔ پخش زنده اجرا نمی‌شود و تزامن تصویر را برهم نمی‌زند. این پوشه در پاک‌سازی روزانهٔ فایل‌های پخش زنده حذف نمی‌شود؛ ظرفیت دیسک باید متناسب با استفاده مدیریت شود.
- فایل‌های صوتی باقی‌مانده در پوشهٔ ضبط پس از توقف یا قطع برنامه بررسی و به صف برگردانده می‌شوند. اگر رسانه یا زمان آن قابل بازیابی نباشد، اصل فایل روی دیسک باقی می‌ماند و خطای بازیابی با مسیر آن ثبت می‌شود. زمان فایل بدون فراداده از زمان ساخت فایل تخمین زده می‌شود و دقت فیزیکی آن قابل تضمین نیست.
- مهلت کلی ثابت ۱۶ ثانیه برای رسانه حذف شده است. پیشرفت نوشتن داده پایش می‌شود؛ صدای در حال پیشرفت به‌دلیل عبور از ۱۶ ثانیه قطع نمی‌شود. توقف پیشرفت یا تأیید برای صدا حدود ۹۰ ثانیه و برای تصویر حدود ۴۵ ثانیه پایش می‌شود؛ مهلت پخش زندهٔ ویدئو همچنان اعمال می‌شود. تنظیمات مسیر آپلود nginx و سرویس هم هماهنگ شده‌اند.
- علت عدم آپلود در لاگ محلی با کد و جزئیات ثبت می‌شود: پاسخ HTTP، خطای نام‌گذاری یا اتصال، TLS، شبکهٔ غیرفعال، توقف پیشرفت، نرسیدن تأیید، دسترسی فایل، اولویت صدا و پایان مهلت ویدئو. نام فایل، شناسهٔ درخواست، تعداد تلاش، زمان، حجم ارسال‌شده و وضعیت صف نیز ثبت می‌شوند. رابط فعال شبکه به‌تنهایی به‌عنوان اثبات دسترسی اینترنت در نظر گرفته نمی‌شود.
- خطاهای تکراری نمونه‌برداری می‌شوند تا گزارش اولیه و اطلاعات مفید میان هزاران پیام یکسان گم نشود. محدودیت‌های ۲۰۰۰ رویداد و ۵۰۰ خطای اخیر حفظ شده‌اند. ارسال گزارش‌ها با صف صدای طولانی به‌طور نامحدود عقب نمی‌افتد. هنگام قطعی ارتباط، گزارش‌های منتظر محلی می‌مانند و پس از برگشت ارتباط منتقل می‌شوند.
- سرور رد یا قطع درخواست‌های آپلود را مستقل ثبت می‌کند. اگر فرستنده فعال باشد و فایل یا تماس جدید نرسد، گزارش عدم دریافت با سن آخرین تماس و آپلود، صف و آخرین علت اعلام‌شده ایجاد می‌کند. هنگام قطعی کامل، علت دقیق سمت ویندوز پس از اتصال دوباره قابل انتقال است؛ سرور از سکوت فرستنده نمی‌تواند علت قطعی را با قطعیت تعیین کند.
- قطع اینترنت، نبود ورودی صدا، خرابی فایل یا پرشدن دیسک قابل جبران با وعدهٔ آپلود فوری نیست. این نسخه برای حفظ فایل سالم، تلاش مجدد و تشخیص قابل بررسی طراحی شده است. پاک‌کردن لاگ‌ها فایل‌های صوتی معوق را حذف نمی‌کند.

## English

Audio is segmented by media duration and is no longer rejected by the video duration ceiling. Long audio is remuxed into smaller pieces without re-encoding; originals survive recovery failures. Interrupted capture files are recovered or retained for inspection. Audio that misses its live deadline moves to a durable deferred queue and is uploaded to an idempotent server archive. Local audio is removed only after a positive durable acknowledgment. Current live audio remains ahead of deferred audio and video.

The fixed 16-second media HTTP timeout is replaced with progress-aware cancellation. Upload failures include reason codes, HTTP responses, file/request IDs, attempts, elapsed time, bytes written and queue age. Offline reports persist and retry, including while a live audio queue is busy. The origin independently reports missing uploads and interrupted/rejected requests. Unknown network causes are reported as unknown rather than being asserted to be an Internet outage.

Server deployment precedes the Windows update: copy the origin, preserve its database/settings, and update the exact nginx upload location to a 90-second client-body/send idle timeout and 120-second proxy response timeout. Public installer downloads remain administrator-protected; signed update metadata remains available to the updater.

## العربية

لم تعد المقاطع الصوتية الطويلة تُرفض بسبب حد مدة الفيديو. تُقسّم دون إعادة ترميز مع الاحتفاظ بالأصل عند فشل الاستعادة. يُحفظ الصوت المتأخر في قائمة مؤجلة ثم يُرفع إلى أرشيف دائم مع كشف الطلبات المكررة، ولا يُحذف محليًا قبل تأكيد الخادم. تبقى أولوية الصوت المباشر أعلى من الصوت المؤجل والفيديو.

استُبدلت مهلة الرفع الثابتة بمراقبة التقدم، مع تسجيل السبب والملف ومعرف الطلب وعدد المحاولات والمدة والبايتات وحالة القائمة. تُرسل التقارير المحفوظة بعد عودة الاتصال، ويسجل الخادم انقطاع الاستقبال والطلبات المرفوضة أو المنقطعة بصورة مستقلة.

## Validation

- Actual 22.656-second AAC audio produces five queued chunks with exactly the original AAC packet count; interrupted capture recovery preserves the same packet count.
- A real Windows upload accepts a response delayed more than sixteen seconds. HTTP 503, connection loss and a negative acknowledgment retain the source file; a subsequent positive acknowledgment drains it.
- Audio older than the live deadline moves through the actual deferred queue to server storage instead of being deleted.
- The origin accepts long audio, archives late audio idempotently and independently records a missing-upload condition with the sender's reported cause.
- Existing real FFmpeg timeline/freeze/recovery/packet-continuity tests pass on Windows and Linux. Real RTMP tests preserve original decoded video frames and upload at 1080p with both tracks. Three-language UI/installer, signed-update integrity, native installer startup, download protection, controls, error retention and traffic tests pass.
