# ZRMM Studio 1.3.0 — Broadcast workspace

Published 2026-12-04: [GitHub release](https://github.com/aa70027/obs-media-relay-studio/releases/tag/v1.3.0) and the existing administrator-only monitoring download on zrmm.ir. The 70,453,248-byte installer has SHA-256 `5daf1256608240b4f9e541d09ca73f332995ada8b144a22d0b9d129bb87288b7`. GitHub asset digest and a complete authenticated website download match the signed local package; unauthenticated installer access remains blocked. No server service restart or buffer change was needed.

## فارسی

این نسخه رابط برنامه را بازطراحی می‌کند: داشبورد با شش کارت وضعیت، پیش‌نمایش، جزئیات مستقل صدا و تصویر و رویدادهای اخیر؛ تنظیمات در هفت بخش کنار صفحه و دکمه‌های ثابت ذخیره و آزمایش در پایین صفحه. زبان‌های فارسی، انگلیسی و عربی، تمام‌صفحه، تغییر اندازه، آیکون کنار ساعت و اعلان خطا حفظ شده‌اند.

کارت‌ها وضعیت واقعی گیرندهٔ RTMP، دریافت تصویر OBS، کنترل WebSocket، پاسخ سرور ارسال، ارسال صدا و ارسال تصویر را نشان می‌دهند. باز بودن پورت به معنی دریافت تصویر نیست؛ دریافت تصویر نیز به معنی تأیید آپلود توسط سرور نیست. زمان آخرین تأیید و صف هر کانال جدا نمایش داده می‌شود. رنگ قرمز و متن خطا علت اختلال را مشخص می‌کنند.

WebSocket اختیاری است و برای نصب جدید پیش‌فرض خاموش است. می‌توانید استریم OBS را دستی روشن کنید. در صورت فعال بودن کنترل خودکار، خطای اتصال یا رمز WebSocket شروع فرستنده، فرمان شروع وب و ارسال رسانهٔ موجود را متوقف نمی‌کند. تنظیم قبلی کاربران حفظ می‌شود. دکمهٔ توقف ابتدا فرستنده را متوقف می‌کند و سپس کنترل اختیاری OBS را انجام می‌دهد.

صدا و تصویر جدا فعال می‌شوند. برای ادامهٔ صدا هنگام نبودن تصویر OBS، یک ورودی صوتی مستقل مانند میکروفون یا کارت صدا انتخاب کنید؛ اگر منبع صدا OBS باشد، بدون رسیدن ورودی OBS صدایی تولید نمی‌شود. اشغال پورت، نبود تصویر یا قطع WebSocket مانع ارسال صدای ورودی مستقل نیست. خطای خود سرور، کلید اتصال یا قطع اینترنت همچنان می‌تواند هر دو آپلود را مختل کند.

### اتصال OBS

1. در «ورودی OBS» مدیریت گیرندهٔ محلی را فعال و پورت و مسیر را انتخاب کنید. آدرس آمادهٔ اتصال همان‌جا نمایش داده می‌شود.
2. برای مثال، با پورت محلی `1935`، در OBS بخش Stream → Custom مقدار Server را `rtmp://127.0.0.1:1935/program` و Stream Key را خالی بگذارید. **پورت داخل آدرس باید با پورت گیرنده یکی باشد.**
3. پورت WebSocket، معمولاً `4455`، جداست و جای پورت RTMP استفاده نمی‌شود. کنترل خودکار را فقط در صورت نیاز فعال کنید.
4. گیرندهٔ مدیریت‌شده فقط متعلق به همین برنامه است. برنامه پردازش دیگری را که پورت را اشغال کرده متوقف نمی‌کند و علت را در داشبورد گزارش می‌دهد. پردازش‌های گیرنده و ضبط متعلق به برنامه با بسته‌شدن یا پایان اجباری آن پاک‌سازی می‌شوند.

### تنظیمات و به‌روزرسانی

هفت بخش تنظیمات: سرور و اتصال، صدا و ورودی‌ها، تصویر و کیفیت، ورودی OBS، کنترل اختیاری OBS، برنامه و اعلان‌ها، به‌روزرسانی. ذخیره در پایین صفحه همیشه در دسترس است. نصب‌کننده از GitHub Releases و دانلود مدیریتی سایت ارائه می‌شود؛ بررسی نسخه و دریافت به‌روزرسانی داخل برنامه نیز برقرار است. امضای RSA و SHA-256 بسته پیش از نصب بررسی می‌شود؛ این امضای ناشرِ به‌روزرسانی است و به معنی گواهی Authenticode ویندوز نیست.

### آزمون‌ها

- رمز و اتصال واقعی پروتکل OBS WebSocket v5 با سرور آزمایشی، فرمان تکراری و کنترل شروع/توقف وب.
- کدگذاری و آپلود واقعی FFmpeg به سرور آزمایشی: صدای مستقل با پورت تصویر اشغال‌شده، WebSocket قطع، فقط صدا و فقط تصویر.
- ورودی RTMP واقعی برای کیفیت ثابت 1080p و حالت بدون تغییر؛ بررسی فریم‌های خروجی.
- آزادشدن پورت گیرندهٔ متعلق به برنامه پس از پایان اجباری فرستنده.
- رندر رابط و نصب‌کننده در سه زبان، تنظیمات و فوتر ثابت در حداقل اندازهٔ پنجره؛ بررسی ترجمه‌ها، آیکون‌ها، کیفیت تطبیقی و تمامیت نصب‌کننده.

آزمایش فیزیکی دوربین و OBS روی رایانهٔ اپراتور انجام نشده؛ سخت‌افزار و رمز دستگاه باید در محیط واقعی بررسی شوند.

## English

The redesigned workspace has six independent status cards, preview, track details and recent events. Settings use seven side categories with a fixed action footer. Persian, English and Arabic, resizing, full screen, tray controls and optional notifications remain supported.

OBS WebSocket control is optional, disabled by default for new installations, and cannot block available audio/video uploads or local/web sender commands. Existing preferences are preserved. Audio-only and video-only operation are supported. Independent microphone/sound-card audio continues when the OBS receiver port is occupied, video is missing or optional WebSocket control fails. Audio selected from OBS still requires the OBS input; server/authentication/network failures may affect both uploads.

The local RTMP receiver port must match the port in the OBS destination, for example `rtmp://127.0.0.1:1935/program` with local port `1935` and an empty stream key. WebSocket port `4455` is separate. The dashboard distinguishes listening, receiving video, WebSocket control and authenticated upload acknowledgments. Foreign processes occupying a port are reported and never terminated. Owned receiver/capture processes are cleaned up on sender termination.

Validation covers real FFmpeg encoding/uploads for four independent-channel/failure scenarios, real RTMP original/1080p input, forced process cleanup, OBS v5 protocol fixtures and remote commands, three-language UI rendering and fixed settings footer, translation coverage, adaptive quality and installer integrity. Physical operator hardware was not tested. Signed update verification uses RSA and SHA-256; it is separate from Windows Authenticode.

## العربية

أُعيد تصميم الواجهة بلوحة تضم ست بطاقات مستقلة للحالة والمعاينة وتفاصيل الصوت والصورة والأحداث الأخيرة. الإعدادات موزعة على سبعة أقسام جانبية، وأزرار الحفظ والاختبار ثابتة أسفل الصفحة. تبقى اللغات الثلاث وملء الشاشة وتغيير الحجم وأيقونة النظام والإشعارات الاختيارية متاحة.

التحكم في OBS عبر WebSocket اختياري ومعطل افتراضياً للتثبيت الجديد. فشله لا يمنع تشغيل المرسل محلياً أو من الويب، ولا يوقف رفع الوسائط المتاحة. يمكن تفعيل الصوت والصورة كلٌّ على حدة. يستمر صوت الميكروفون أو بطاقة الصوت المستقلة عند تعذر استقبال الصورة أو انشغال منفذ RTMP. أما اختيار صوت OBS فيتطلب وصول مدخله. قد يؤثر انقطاع الإنترنت أو فشل الخادم أو المصادقة في الرفعين.

يجب أن يطابق منفذ RTMP المحلي المنفذ في عنوان OBS، مثل `rtmp://127.0.0.1:1935/program` والمنفذ المحلي `1935`، مع مفتاح بث فارغ. منفذ WebSocket، عادة `4455`، مستقل. تعرض اللوحة الاستماع واستقبال الصورة والتحكم وتأكيدات رفع الصوت والصورة بشكل منفصل. لا تُغلق العمليات الأخرى التي تشغل المنفذ؛ تُعرض المشكلة للمشغل.

شملت الاختبارات الترميز والرفع الفعليين، استقلال القنوات عند فشل الصورة أو WebSocket، استقبال RTMP بجودة 1080p وبدون تغيير، تنظيف العمليات، أوامر الويب وبروتوكول OBS التجريبي، عرض اللغات الثلاث وثبات أزرار الإعدادات وسلامة المثبت. لم تُختبر أجهزة المشغل الفعلية.
