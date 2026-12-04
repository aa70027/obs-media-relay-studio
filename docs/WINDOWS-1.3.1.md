# ZRMM Studio 1.3.1 — Installation and live OBS input

Published 2026-12-04: [GitHub release](https://github.com/aa70027/obs-media-relay-studio/releases/tag/v1.3.1) and the administrator-only monitoring download on zrmm.ir. The 70,461,440-byte installer has SHA-256 `33c9f5132c60a68bff601a7b698991f42c37737a4c2f9b8ee30fa3525f00f35c`. The GitHub asset digest and a complete authenticated website download match the signed package; unauthenticated installer access remains blocked.

## فارسی

- مسیر نصب در نصب‌کننده قابل ویرایش و انتخاب با دکمهٔ انتخاب پوشه است. مسیر انتخابی برای آپدیت‌های بعدی و حذف نصب در اطلاعات نصب ویندوز حفظ می‌شود. پوشهٔ خالی یا محل نصب قبلی برنامه انتخاب کنید؛ ریشهٔ درایو و پوشهٔ داده‌های برنامه پذیرفته نمی‌شود.
- ایجاد میان‌بر دسکتاپ اختیاری است؛ انتخاب آن در نصب مجدد و آپدیت حفظ می‌شود. میان‌بر منوی Start باقی است. حذف نصب، فایل‌های تنظیمات و گزارش‌های کاربر را حفظ می‌کند.
- ارتباط OBS WebSocket در بررسی‌های وضعیت و فرمان‌های شروع/توقف باز می‌ماند. اتصال جدید فقط برای اتصال اولیه، تغییر اطلاعات اتصال یا بازیابی پس از خطا لازم است. خاموش کردن کنترل اختیاری، اتصال کنترلی را می‌بندد.
- پیش‌نمایش و وضعیت دریافت تصویر مستقیماً از ورودی محلی OBS، مستقل از ضبط و ارسال، بررسی می‌شوند. آخرین تصویر هر پنج ثانیه به‌روز می‌شود؛ پس از قطع ورودی، آخرین تصویر باقی می‌ماند و وضعیت دریافت تازه جدا نشان داده می‌شود. در OBS باید استریم به گیرندهٔ محلی روشن باشد؛ این پیش‌نمایش از بوم خاموش OBS تصویر نمی‌گیرد و به سرور آپلود نمی‌کند.
- هنگام قفل کوتاه فایل در ویندوز، تحویل قطعهٔ کامل به صف دوباره امتحان می‌شود تا رقابت بستن فایل FFmpeg باعث کنار رفتن قطعه نشود.
- فریم‌بندی داخلی پردازش صدا با اندازهٔ فریم AAC هماهنگ شده است تا نمایش سطح صدا، برش قطعه‌ها را به گام‌های یک‌چهارم ثانیه‌ای محدود نکند.
- در سرویس سرور، تعداد رشته‌های انکودر متناسب با CPU و با سقف مشخص انتخاب می‌شود و پردازش صدا و تصویر موازی است. تصویر ثابتِ جایگزین از آخرین فریم استخراج می‌شود و فقط یک JPEG نوشته می‌شود؛ کیفیت‌ها و بیت‌ریت‌های تصویر و بافر تغییر نمی‌کنند. این اصلاح برای جلوگیری از عقب‌افتادن ساخت خروجی‌های HLS روی سرور فعلی انجام شد.
- صدا در سرور، با حفظ زیر و بمی، به زمان قطعه و شبکهٔ پیوستهٔ فریم‌های AAC هم‌تراز می‌شود؛ فریم تأخیر اولیهٔ انکودر دوباره پخش نمی‌شود. این مرحله از فاصله یا هم‌پوشانی صوتی در مرز فایل‌ها جلوگیری می‌کند. سرور به ابزار `ffprobe` کنار `ffmpeg` نیاز دارد؛ نصب‌کنندهٔ سرور وجود آن را بررسی می‌کند.

### راه‌اندازی

پورت RTMP محلی و پورت داخل آدرس OBS باید یکسان باشند؛ نمونهٔ پیش‌فرض `rtmp://127.0.0.1:1935/program`، پورت `1935` و Stream Key خالی است. پورت WebSocket، معمولاً `4455`، مستقل است. کنترل WebSocket همچنان اختیاری است و نبود آن مانع دریافت RTMP یا ارسال صدای ورودی مستقل نیست.

برای مشاهدهٔ تصویر بدون ارسال اینترنتی، برنامه را باز کنید و استریم OBS به گیرندهٔ محلی را دستی روشن کنید. کارت «دریافت تصویر از OBS» و پیش‌نمایش فعال می‌شوند؛ کارت‌های ارسال می‌توانند متوقف بمانند. برای ارسال هم‌زمان صدا و تصویر، هر دو خروجی را در تنظیمات فعال کنید و «ضبط و ارسال» را بزنید یا از فرمان شروع مرکز کنترل استفاده کنید.

### بررسی‌ها

نصب واقعی در مسیر متفاوت، گزینهٔ میان‌بر روشن/خاموش، حفظ انتخاب‌ها، حذف نصب و نصب مجدد با حفظ تنظیمات بررسی شدند. رابط و نصب‌کننده در فارسی، انگلیسی و عربی، بررسی امضا و تمامیت بسته، یک قفل واقعی فایل ویندوز، اتصال پایدار OBS v5، فرمان‌های تکراری وب و خطای رمز OBS آزمایش شدند. آزمون فرمان وب با حلقهٔ واقعی پیام‌های WinForms اجرا می‌شود تا رفتار اتصال پایدار در محیط رابط کاربری بررسی شود.

آزمون دریافت RTMP واقعی پیش از آغاز ضبط/ارسال، کیفیت بدون تغییر و 1080p، استقلال صدا و تصویر در خطای پورت و WebSocket و پاک‌سازی پردازش‌ها موفق بود. آزمون سرور شامل صدا هنگام نبود تصویر، بازیابی تصویر، هم‌ترازی زمان‌ها و شمارندهٔ پیوستگی MPEG-TS است.

آزمون واقعی روی همین رایانه با OBS 33.0.3 و بافر ۱۲۰ ثانیه انجام شد. نتیجهٔ نهایی در [گزارش قابل بررسی](validation/windows-1.3.1-live.json) ثبت شده است. صدا: 61 قطعه و 305 ثانیه؛ تصویر: 61 قطعه و 305 ثانیه؛ قطعهٔ گمشده: صفر. در حالت پایدار خطای فرستنده، فریز تصویر یا عقب‌افتادن پخش ثبت نشد. کل ۳۰۰ ثانیهٔ خروجی نهایی از HTTPS عمومی سایت دریافت و صدا و تصویر آن بدون خطای رمزگشایی بررسی شد. زمان بسته‌های صوتی و تصویری پیوسته بود و صدای غیرساکت تأیید شد. پلیر مرورگر نیز در حالت 1080p با صدای فعال بررسی شد؛ در 148.058 ثانیهٔ مشاهده، زمان پخش 147.630 ثانیه جلو رفت و پلیر آمادهٔ پخش باقی ماند. پس از آزمون ارسال و استریم OBS متوقف شدند؛ نسخهٔ نصب‌شده و کلید جدید در تنظیمات باقی‌اند. کلید ارسال قبلی روی سایت رد و کلید جدید پذیرفته شد. هیچ کلید ارسال یا رمز OBS در مخزن قرار ندارد. نصب واقعی، کنترل API، مشاهدهٔ وضعیت رابط و رندر خودکار سه‌زبانه بررسی شدند.

## English

The installer supports a custom installation folder and an optional desktop shortcut, retaining both for subsequent updates. Start-menu integration and uninstall remain available; user settings and logs survive uninstall. Choose a dedicated empty folder or the existing application folder.

OBS WebSocket now keeps one authenticated connection for status polling and start/stop commands. A new connection is required only on first connection, connection-setting changes or recovery. OBS control remains optional.

A separate local RTMP reader updates OBS input status and the latest preview every five seconds, even while capture/upload is stopped. OBS must publish to the local receiver. The preview does not upload media, and preserves the last picture after input loss while reporting freshness separately. Completed segment handoff retries short Windows sharing locks instead of losing the segment. Audio processing uses AAC-sized frames so level metering does not quantize segment boundaries to quarter-second batches.

The origin prepares audio and video concurrently with bounded CPU-scaled encoder threads and writes only the final JPEG frame used during picture outages. Video rendition dimensions, bitrates and playback buffer are preserved. Captured audio is fitted to the slot duration without changing pitch, encoded on a shared AAC frame grid and muxed with its timestamps intact; duplicated priming packets are removed. The server requires `ffprobe` beside `ffmpeg`, checked by its installer. Windows tests cover installation choices, uninstall/reinstall, real sharing locks, persistent OBS protocol sessions, asynchronous WinForms web commands, real RTMP preview before upload, original/1080p forwarding and independent channel failures. Server tests include short/long captured audio, freeze/recovery, timestamps and transport continuity. Verified deployment results appear below.

## العربية

يمكن اختيار مجلد التثبيت وتفعيل اختصار سطح المكتب أو إلغاؤه، مع حفظ الاختيار للتحديثات التالية. تبقى إعدادات المستخدم وسجلاته بعد إزالة التطبيق. اختر مجلداً مخصصاً فارغاً أو مجلد تثبيت التطبيق السابق.

يبقى اتصال WebSocket الموثّق مفتوحاً بين فحوص الحالة وأوامر البدء والتوقف. التحكم بـ OBS اختياري. تُحدّث حالة مدخل RTMP والمعاينة المحلية كل خمس ثوانٍ دون اشتراط بدء التسجيل والرفع. يجب تشغيل البث من OBS إلى المستقبل المحلي؛ لا ترفع المعاينة أي وسائط إلى الخادم. تبقى آخر صورة عند فقد المدخل مع إظهار حالة الاستقبال الحديث بشكل مستقل.

تُعاد محاولة نقل المقاطع عند قفل الملفات المؤقت في Windows. حُسّن توزيع خيوط الترميز واستخراج الإطار الثابت في الخادم مع الحفاظ على الجودات ومعدلات البت والمخزن المؤقت. شملت الاختبارات خيارات المثبت واللغات الثلاث والتثبيت الفعلي وإعادة التثبيت وقفل الملفات وبروتوكول OBS وأوامر الويب واستقلال القنوات وتزامن الصوت والصورة واستمرارية النقل.


## Verified deployment — 2026-12-04

The installed Windows sender and actual OBS completed a continuous five-minute upload test. All media was acknowledged without missing segments. A complete 300-second HLS interval was downloaded through the public HTTPS player URLs and decoded without errors; audio/video packet timing and non-silent audio were verified. The browser played 1080p with sound enabled; its playback clock advanced almost one-for-one with elapsed observation time. The old sending key was revoked and the replacement stored in the site control configuration and Windows DPAPI settings. Sending and OBS streaming were stopped after testing. See [machine-readable results](validation/windows-1.3.1-live.json). No credentials are included.
