# ZRMM Studio 1.3.5 — 2026-12-11

## فارسی

مشکل جابه‌جایی پس از وقفه بازتولید شد: در ورودی دارای وقفهٔ سه‌ثانیه‌ای، نشانگر صدای ثانیهٔ ۷ نزدیک ثانیهٔ ۴ پخش می‌شد. تبدیل مستقیم بسته‌های صوتیِ دارای فاصلهٔ زمانی به PCM، فاصله را حذف می‌کرد. برش تصویر پیش از بازسازی فریم‌های مفقود نیز می‌توانست اولین فریم پس از وقفه را زودتر از موعد نشان دهد.

سرور اکنون پیش از برش و چسباندن، خط زمانی اصلی هر ورودی را بازسازی می‌کند: جای نمونه‌های صوتی نرسیده سکوت و جای فریم‌های نرسیده تصویر قبلی قرار می‌گیرد. اصلاح خودکار پرش زمانی MPEG-TS در FFmpeg برای این مسیر غیرفعال شده تا وقفه‌های بالاتر از ده ثانیه نیز زمان محتوا را کوتاه نکنند. قطعهٔ دیررس فقط از بخشی که هنوز منتشر نشده استفاده می‌شود و ترتیب رسیدن فایل‌ها زمان پخش را تعیین نمی‌کند.

فرستنده زمان اصلی بسته‌ها را در قطعه‌های ضبط حفظ و زمان شروع و مدت واقعی را از فایل اندازه‌گیری می‌کند. گردش شمارندهٔ ۳۳ بیتی MPEG-TS به زمان UTC متناظر برگردانده می‌شود. نگاشت ساعت سرور برای هر اجرای ضبط روی دیسک ثابت می‌ماند؛ دریافت دوبارهٔ تنظیمات یا بازیابی فایل بعد از بسته‌شدن برنامه، زمان قبلی محتوا را جابه‌جا نمی‌کند. تقسیم صدای بلند نیز فاصله‌های زمانی را حفظ می‌کند. پوشه‌های ضبط نسخه‌های قبلی همچنان قابل بازیابی‌اند.

نام فایل صف شامل زمان عددی شروع، مدت، طول هدف، شناسهٔ یکتا و تاریخ و ساعت UTC تا میلی‌ثانیه است. زمان عددی با شش رقم اعشار در اطلاعات ارسال حفظ می‌شود. نام فایل برای تشخیص و بررسی است؛ سرور با زمان واقعی محتوا و فاصلهٔ داخل فایل همگام می‌کند، نه زمان آپلود.

دقت برچسب زمان با دقت فیزیکی پخش یکسان نیست. خروجی تصویر ۲۵ فریم در ثانیه است، یعنی فاصلهٔ فریم‌ها ۴۰ میلی‌ثانیه؛ AAC نیز بسته‌های ۱۰۲۴ نمونه‌ای دارد. برابری مطلق صفر میلی‌ثانیه یا جبران خودکار تأخیر فیزیکی نامعلوم کارت صدا و دوربین تضمین نمی‌شود. تنظیم تأخیر صوتی موجود برای منابع مستقل حفظ شده است.

نسخهٔ امضاشدهٔ ویندوز و کد سرور در سایت منتشر شده‌اند. برای استفاده از روش جدید ثبت زمان، فرستنده نیز باید به ۱.۳.۵ ارتقا یابد. انتشار گیت‌هاب ۱.۳.۵ شامل اصلاحات ۱.۳.۴ و ۱.۳.۵ و همان نصب‌کنندهٔ امضاشدهٔ سرور است.

## English

Fix A/V displacement after timestamp gaps. Materialize missing audio samples and video frames on the original timeline before trimming and concatenation. Preserve MPEG-TS discontinuities above ten seconds instead of allowing FFmpeg to collapse them. Late video is sought to its unpublished tail.

The sender retains packet timestamps, measures actual packet intervals, unwraps the 33-bit MPEG-TS clock and persists a fixed server-clock mapping per capture run. Interrupted audio recovery and lossless splitting retain that mapping. Queue names include a unique ID and UTC milliseconds; six-decimal numerical metadata remains authoritative. Old queue and capture formats remain supported.

Timestamp precision does not guarantee zero physical A/V latency: output video is quantized to 25 fps and AAC to codec frames. Independent audio hardware may still require the existing manual delay calibration.

## العربية

أُصلح تقديم الصوت أو الصورة بعد انقطاع زمني داخل الملف. يُعاد بناء الخط الزمني الأصلي قبل القص والدمج، مع صمت للصوت المفقود وتجميد للفيديو المفقود فقط. يحتفظ المرسل بتوقيت الحزم الحقيقي ويحفظ ربط الساعة لاستعادة الملفات بعد إعادة التشغيل. تتضمن الأسماء معرفًا فريدًا ووقت UTC بالمللي ثانية، مع بقاء بيانات التوقيت الرقمية المرجع الأساسي. دقة التشغيل محدودة بإطارات الفيديو والصوت وليست ضمانًا لفارق صفر مللي ثانية.

## Validation

- Reproduced the previous 3-second audio advancement using actual FFmpeg media.
- A sub-100 ms packet gap retained the later PCM marker within one 48 kHz sample of the reference.
- A 13-second MPEG-TS gap retained the later audio marker within 3 ms of its encoded reference.
- Real AAC/H.264 tests covered internal gaps, fractional `.137` starts, frozen/silent intervals, reversed arrival, partially late video and origin restart. Recovered audio/video marker differences were tens of milliseconds, with no accumulated multi-second displacement. Tests passed on Windows and production Linux in isolated data directories.
- Windows tests verified actual packet UTC, MPEG-TS rollover, frozen clock mapping despite a changed server offset, closed/partial capture recovery and unique millisecond UTC filenames.
- Real RTMP capture/upload passed in Original and 1080p modes; Original retained identical decoded video frames.
- Existing timeline/freeze/AAC continuity, same-second handoff, audio recovery/lossless split, delayed HTTP response, error retry, negative acknowledgment and deferred archive tests passed.
- The three-language application and installer, native Windows launcher, integrity rejection and adaptive quality checks passed.
- Installer: 110,366,720 bytes; SHA-256 `ed2da4990c4928e332e24012243dbece2608541b7aaaeb92829144b684601ebd`.

Production deployment backs up the origin, timeline module and SQLite state, preserves the configured buffer and verifies service startup. Release activation verifies the complete authenticated HTTPS download and keeps installer downloads administrator-protected. Test media is not injected into the active production broadcast.
