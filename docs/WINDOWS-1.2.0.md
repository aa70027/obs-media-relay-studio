# ZRMM Studio 1.2.0

Amir Rahimi — https://github.com/aa70027

## فارسی

این نسخه ده مورد درخواست‌شده را پوشش می‌دهد: آپدیت اینترنتی از GitHub و سرور، رابط سه‌زبانه، نصب‌کنندهٔ سه‌زبانه با انتخاب اولیهٔ زبان، تنظیمات مستقل کاربران جدید، نام و لینک سازنده در برنامه و نصب‌کننده، کنترل اعلان‌های ویندوز، کنترل شروع/توقف OBS، نمایش وضعیت OBS، هماهنگی فرمان‌های وب با OBS و کیفیت‌های جدید 1080p و بدون تغییر.

### اتصال OBS

در OBS از Tools → WebSocket Server Settings، سرور WebSocket را فعال کنید. در برنامه میزبان، پورت (پیش‌فرض 4455) و رمز همان OBS را وارد و تست کنید. این پروتکل نسخهٔ ۵ است. در حالت پیش‌فرض گیرندهٔ محلی، مقصد Stream / Custom را `rtmp://127.0.0.1:1935/program` بگذارید و Stream Key را خالی بگذارید. پورت و مسیر محلی در برنامه قابل تغییرند؛ تنظیم مقصد OBS باید با آن‌ها هماهنگ شود. برای گیرندهٔ جداگانه، مدیریت محلی را خاموش و آدرس ورودی را وارد کنید.

شروع برنامه یا فرمان start وب، اگر ورودی به OBS نیاز داشته باشد، گیرنده را آماده می‌کند و OBS را در صورت خاموش بودن استریم روشن می‌کند. stop استریم OBS و ارسال را متوقف می‌کند؛ pause فقط فرستنده را مکث می‌کند تا ورودی آماده بماند. فرمان‌ها Toggle نیستند: اجرای دوبارهٔ start استریم را خاموش نمی‌کند. نتیجهٔ ناموفق اتصال به OBS به وب نیز ناموفق اعلام می‌شود. بدون اجرای برنامهٔ ویندوزی، کنترل API ممکن نیست. برای رادیوی صرفاً ورودی صوتی مستقل، OBS لازم نیست. کنترل خودکار OBS را می‌توان خاموش کرد.

### کیفیت

- Auto: همان تغییر تطبیقی قبلی بین 360p، 480p و 720p.
- 360p، 480p، 720p و 1080p: رزولوشن ثابت با بیت‌ریت هدف به‌ترتیب 550، 1200، 2800 و 5000 kbps و خروجی 25 fps.
- بدون تغییر: `-c:v copy`؛ ویدئوی از قبل فشرده‌شدهٔ OBS بدون کدگذاری دوباره، تغییر رزولوشن، نرخ فریم یا بیت‌ریت انکودر قطعه‌بندی می‌شود. اندازهٔ نهایی فایل شامل سربار ظرف MPEG-TS است؛ کاهش حجم اضافه بدون تغییر محتوای فشرده وعده داده نمی‌شود. صدا همچنان مسیر فشرده‌سازی مستقل خود را دارد.

در حالت بدون تغییر، برای قطعه‌های سالم و هم‌تراز، فاصلهٔ فریم کلیدی OBS را یک ثانیه و خروجی را H.264 تنظیم کنید. برنامه بیت‌ریت خود OBS را تغییر نمی‌دهد. صف، اولویت صدا و انقضای قطعه همچنان فعال‌اند، اما کیفیت این حالت به‌صورت خودکار کاهش نمی‌یابد. خروجی HLS سرور مستقل است و چهار کیفیت 1080/720/480/360 تولید می‌کند؛ «بدون تغییر» مربوط به ارسال ویندوز به سرور است.

پس از ارتقای سروری که تاریخچهٔ پخش قبلی دارد، کیفیت تازهٔ 1080 زمانی در فهرست پلیر ظاهر می‌شود که تمام قطعه‌های پنجرهٔ پخش آن آماده باشند؛ با قطعه‌های پنج‌ثانیه‌ای و پنجرهٔ فعلی ۱۸۰ قطعه، حداکثر حدود ۱۵ دقیقه پخش تازه لازم است. این کار از درخواست فایل‌های 1080 قدیمی و ناموجود جلوگیری می‌کند.

### تنظیمات و آپدیت

زبان، اعلان‌ها، شروع با ورود به ویندوز و شروع خودکار پخش، آدرس سرور، کلید ارسال، ورودی صدا، انکودر، کیفیت، طول قطعه، هم‌زمانی صدا، WebSocket، گیرندهٔ محلی/خارجی و منبع آپدیت قابل تنظیم‌اند. بافر مطابق رفتار قبلی از سرور دریافت می‌شود. توکن ارسال، رمز OBS و توکن GitHub در تنظیمات با Windows DPAPI محافظت می‌شوند و از لاگ حذف می‌شوند.

مخزن پیش‌فرض `aa70027/obs-media-relay-studio` است. حالت Auto هر دو منبع GitHub و سرور را بررسی و جدیدترین نسخهٔ معتبر قابل دسترس را انتخاب می‌کند. برای مخزن خصوصی، توکن با دسترسی خواندن Contents لازم است؛ بدون توکن مسیر سایت همچنان کار می‌کند. آدرس خالی پوشهٔ آپدیت به معنی `releases/` زیر آدرس سرویس انتخابی است. برای فورک مستقل، کلید انتشار خود را در ساخت تعبیه کنید؛ کلید خصوصی هرگز در مخزن یا بسته قرار نمی‌گیرد.

هر انتشار GitHub باید فایل `latest.json` امضاشده و نصب‌کنندهٔ متناظر داشته باشد؛ برچسب انتشار `v1.2.0` یا `1.2.0` است. امضای RSA و SHA-256 پیش از اجرای نصب‌کننده بررسی می‌شوند. نسخهٔ فعلی با نصب‌کنندهٔ قبلی و داده‌های تنظیمات سازگار است. نصب‌کنندهٔ بومی پیش از .NET زبان را می‌پرسد و در به‌روزرسانی خودکار زبان انتخابی برنامه حفظ می‌شود.

## English

The app and installer support Persian, English and Arabic. Select the app language in Settings; the native installer asks before checking prerequisites. Amir Rahimi's GitHub credit appears in both. Windows notifications and Windows sign-in startup are optional.

Enable OBS WebSocket v5 under Tools, then enter its host, port (4455 by default) and password in the app. Start prepares the local receiver and starts OBS streaming if needed. Stop stops both; Pause only pauses the sender. Web API commands use the same path and report OBS failures. Repeated commands are idempotent. Local RTMP port/path and external input URLs are configurable. Independent audio-only radio does not require OBS.

Auto preserves the existing adaptive 360/480/720 behavior. Fixed profiles are 360/480/720/1080 at 550/1200/2800/5000 kbps and 25 fps. Unchanged forwards already compressed OBS video with stream copy: no video re-encoding, scaling, frame-rate filter or encoder-bitrate change. Container overhead may differ. Use H.264 and a one-second OBS keyframe interval for aligned segments. Audio processing remains independent; server HLS rendition encoding remains separate. Queue expiry and audio priority still apply in Unchanged mode.

Configure the server/key, audio input, encoder, quality, segment duration, audio offset, OBS connection, receiver and update provider for your deployment. Auto update discovery checks GitHub Releases and your server and selects the newest valid available package. Private repositories need a Contents-read token. Server updates remain available without a GitHub token. The app verifies the embedded publisher RSA key and SHA-256 before launching an installer. All three saved credentials are DPAPI-protected and redacted in logs. Forks must embed their own release public key and keep their private signing key outside the repository.

GitHub releases contain the signed `latest.json` and matching `ZRMM-Studio-VERSION-Setup.exe`. The publication workflow reconstructs the locally tested installer from parts on a dedicated release branch and verifies the publisher signature and full hash before publishing assets. No signing private key or production credential is used by GitHub Actions. Source changes remain on main; binary transport parts remain on the release branch.

## العربية

يدعم البرنامج والمثبت الفارسية والإنجليزية والعربية. تُختار لغة البرنامج من الإعدادات، ويطلب المثبت الأصلي اللغة قبل فحص المتطلبات. يظهر اسم Amir Rahimi ورابط GitHub في كليهما. يمكن تعطيل إشعارات Windows والتشغيل عند تسجيل الدخول.

فعّل WebSocket الإصدار الخامس من قائمة Tools في OBS، ثم أدخل المضيف والمنفذ (4455 افتراضيًا) وكلمة المرور في البرنامج. يجهز أمر البدء المستقبل المحلي ويشغّل بث OBS عند الحاجة. يوقف Stop الإرسال وبث OBS معًا؛ يوقف Pause المرسل مؤقتًا فقط. تستخدم أوامر الويب المسار نفسه وتُبلغ عن أخطاء OBS. لا يؤدي تكرار أمر البدء إلى إيقاف البث. منفذ ومسار RTMP المحليان وعنوان المستقبل الخارجي قابلان للتعديل. الراديو من إدخال صوت مستقل لا يحتاج إلى OBS.

يحافظ Auto على التكيف السابق بين 360 و480 و720. الجودات الثابتة 360 و480 و720 و1080 تعمل بمعدلات هدف 550 و1200 و2800 و5000 kbps و25 إطارًا في الثانية. يمرر «بدون تغيير» فيديو OBS المضغوط دون إعادة ترميز أو تغيير الأبعاد أو معدل الإطارات أو معدل بت المُرمّز؛ قد تختلف كلفة حاوية الملف. اضبط OBS على H.264 وفاصل إطار رئيسي ثانية واحدة. يبقى الصوت مستقلاً، ويظل ترميز جودات HLS على الخادم منفصلاً. تستمر أولوية الصوت وصلاحية المقاطع.

اضبط الخادم ومفتاح الإرسال والمداخل والمُرمّز والجودة ومدة المقطع ومزامنة الصوت وOBS والمستقبل ومصدر التحديث حسب بيئتك. يفحص Auto إصدارات GitHub والخادم ويختار أحدث حزمة صالحة متاحة. يحتاج المستودع الخاص إلى رمز قراءة Contents؛ وتبقى تحديثات الموقع متاحة بدونه. يتحقق البرنامج من توقيع RSA وبصمة SHA-256 قبل تشغيل المثبت. تُحمى بيانات الاتصال الثلاثة بـ DPAPI وتُحذف من السجلات. للمستودع المستقل، ضمّن مفتاح النشر العام الخاص بك واحتفظ بالمفتاح الخاص خارج المستودع.

## Validation

Validated on the build workstation: native x86 bootstrap/x64 CLR startup and corrupt-payload rejection; all three app/installer languages and layout direction; DPAPI round trips; authenticated OBS v5 start/stop with repeated commands; the real form's web-command route including authentication-failure acknowledgments; signed manifest/download checks including corrupt-download cleanup; actual RTMP capture/upload and preview at 1080p and unchanged mode, with identical decoded source/received frames in unchanged mode; origin HLS renditions, freeze/audio recovery and transport continuity. Native desktop automation was unavailable in this session (`GetCursorPos: Access denied`); interface rendering and construction were checked by the app's test harness. A physical OBS installation was not present: WebSocket behavior was tested against a local protocol fixture.

Published as [v1.2.0](https://github.com/aa70027/obs-media-relay-studio/releases/tag/v1.2.0). The [release publication workflow](https://github.com/aa70027/obs-media-relay-studio/actions/runs/46487520286) verified the signed installer before publishing. The [Windows GitHub updater check](https://github.com/aa70027/obs-media-relay-studio/actions/runs/46488075219) then compiled the real .NET Framework updater and successfully downloaded and verified the actual private-repository release using a read-only workflow token. No installer was executed by that check.

Linux/FFmpeg origin tests also passed before deployment. The live HTTPS manifest reports 1.2.0; authenticated HTTPS installer download matches the GitHub asset at 70,432,768 bytes and SHA-256 `a29125cd7cbab5b55885d982e7384b4ff8c129918c13386cedfcf41e8606cc51`. Anonymous installer requests remain HTTP 401. The origin and Nginx remain active and the 120-second buffer was preserved.
