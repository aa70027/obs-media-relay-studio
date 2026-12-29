# OBS Media Relay Studio

Server update: [30-day browser logins and independent daily presence](docs/SERVER-SESSION-PRESENCE.md).

Server update: [archive bulk actions, dashboard views and role permissions](docs/SERVER-ACCESS-DASHBOARD.md).

Latest Windows update: [1.3.5 — preserve A/V timing across outages](docs/WINDOWS-1.3.5.md), available on the server and in GitHub Releases. حفظ هم‌زمانی صدا و تصویر پس از وقفه و ثبت زمان واقعی قطعه‌ها. الحفاظ على تزامن الصوت والفيديو بعد الانقطاع.

[فارسی](#فارسی) · [English](#english) · [العربية](#العربية)

**OBS → Windows relay → server → HLS video / internet radio**

Source of the existing **ZRMM Studio** application, published under the descriptive repository name **OBS Media Relay Studio**. Executable names, settings, services and API paths retain their original `ZRMM` branding.

## فارسی

### معرفی و شیوهٔ کار

**OBS Media Relay Studio** برای دریافت صدا و تصویر OBS روی یک رایانهٔ ویندوزی، آماده‌سازی و ارسال آن‌ها به سرور و ارائهٔ پخش اینترنتی ساخته شده است. مخزن شامل فرستندهٔ ویندوزی، سرویس مبدأ پخش، صفحات پخش وب، رادیوی اینترنتی و اجزای نظارت است.

OBS از طریق RTMP به **MediaMTX روی همان رایانه** متصل می‌شود. برنامهٔ Windows با **FFmpeg** صدا و تصویر را پردازش می‌کند، قطعه‌های رسانه را در صف محلی قرار می‌دهد و با دریافت تأیید از سرور، از طریق HTTP/HTTPS می‌فرستد. سرویس Python و FFmpeg روی سرور خروجی **HLS** و رادیو را آماده می‌کنند. نرم‌افزار ویندوزی واسط ارسال است؛ این طرح ارسال مستقیم RTMP از OBS به سرور اصلی نیست.

### برای چه کاربردهایی مناسب است؟

- پخش یک‌طرفهٔ همایش، سخنرانی، مراسم، رویداد فرهنگی و برنامهٔ سازمانی که در OBS تولید می‌شود.
- کلاس، کارگاه و برنامهٔ آموزشی که به گفت‌وگوی لحظه‌ای با مدرس نیاز ندارد.
- رادیوی اینترنتی با صدای OBS یا ورودی صوتی Windows و کنترل مستقل صدا و تصویر.
- انتقال خروجی یک استودیو یا محل برگزاری به سرور وب برای تماشا در سایت یا VLC.
- نظارت اپراتور بر ورودی، ضبط و ارسال قطعه‌ها، صف، خطاها و ترافیک دریافتی سرور.

### امکانات

- دریافت OBS روی `rtmp://127.0.0.1:1935/program` با Stream Key خالی.
- رابط WinForms، انتخاب منبع صدا و تأخیر آن، طول قطعه، کنترل صدا/تصویر و شروع خودکار اختیاری.
- بررسی انکودرهای سخت‌افزاری در حالت Auto و بازگشت به CPU در شرایط خطای مشخص؛ پشتیبانی به سخت‌افزار وابسته است.
- صف محلی ماندگار، تلاش مجدد برای ارسال و حذف قطعه‌های بسیار قدیمی طبق بافر پخش؛ صف، آرشیو نامحدود ضبط نیست.
- بافر قابل تنظیم سرور با مقدار پیش‌فرض **۱۲۰ ثانیه**، خروجی HLS با کیفیت‌های 720p، 480p و 360p و ادامهٔ صدا با تصویر ثابت در برخی وقفه‌های کوتاه تصویر.
- فرمان شروع/توقف رادیو از مرکز کنترل، ارسال گزارش خطا و نمودار یک‌ثانیه‌ای دریافت صدا، تصویر و مجموع بایت‌ها.
- بررسی SHA-256 و امضای RSA بستهٔ به‌روزرسانی؛ محافظت کلید اتصال ذخیره‌شده با Windows DPAPI.
- اجزای PWA و Web Push سایت؛ عملکرد نصب و اعلان به مرورگر، سیستم‌عامل و تنظیمات وابسته است.

### الزامات و محدودیت‌ها

این سامانهٔ **یک‌طرفه و بافردار** برای تماس ویدئویی دوطرفه، جلسهٔ تعاملی، کنترل آنی یا تأخیر کمتر از یک ثانیه مناسب نیست. بافر پیش‌فرض، کدگذاری و بافر پلیر به تأخیر اضافه می‌شوند. صف و تلاش مجدد نیز پخش بدون وقفه در همهٔ قطعی‌های اینترنت را تضمین نمی‌کنند.

فرستنده به Windows ‏64-bit و **.NET Framework 4.8**، OBS برای ورودی تصویر، FFmpeg و MediaMTX نیاز دارد. ساخت نصب‌کنندهٔ بومی به Zig و Python هم نیاز دارد. تکمیل سرور موجود به Linux، Nginx، systemd، Python 3.9+، PHP، curl و FFmpeg دارای `libx264` نیاز دارد. سرویس اصلی به‌صورت پیش‌فرض روی `127.0.0.1:18742` است.

نصب‌کنندهٔ سرور **به سایت PHP موجود ZRMM و صفحات ورود و مدیریت آن وابسته است**؛ برای سرور خالی باید این یکپارچه‌سازی تطبیق داده شود. خصوصی‌بودن مخزن، پخش را خصوصی نمی‌کند: در یکپارچه‌سازی فعلی، صفحهٔ ویدئو و پیوند زمان‌دار VLC عمومی‌اند؛ رادیو از ورود سایت استفاده می‌کند.

### شروع کار

1. راهنمای [نسخهٔ ۱.۲.۰](docs/WINDOWS-1.2.0.md) را بخوانید و نصب‌کنندهٔ امضاشده را از [Releases](https://github.com/aa70027/obs-media-relay-studio/releases/latest) دریافت کنید؛ ساخت از سورس نیز در [Build and deployment](#build-and-deployment) توضیح داده شده است.
2. پس از آماده‌سازی سایت، آدرس سرویس و کلید فرستنده را در برنامهٔ ویندوز وارد کنید.
3. در OBS مسیر `Settings → Stream → Custom`، مقدار Server را `rtmp://127.0.0.1:1935/program` قرار دهید و Stream Key را خالی بگذارید.
4. استریم OBS را دستی روشن کنید؛ در صورت تمایل برای کنترل خودکار، WebSocket نسخهٔ ۵ را در OBS و بخش «کنترل اختیاری OBS» برنامه فعال و اطلاعات اتصال را وارد کنید. خطای کنترل OBS مانع ارسال ورودی‌های موجود نیست.
5. صف، بافر و خروجی واقعی مرورگر/VLC را بررسی کنید. برای ورودی صوتی مستقل، هم‌زمانی را با رویدادی مانند دست‌زدن تنظیم کنید.

جزئیات سایت و راهنمای قبلی در [راهنمای اصلی فارسی](docs/ORIGINAL-ZRMM-README.fa.md) حفظ شده است.

## English

### Purpose and architecture

**OBS Media Relay Studio** receives an OBS audio/video feed on a Windows workstation, prepares and uploads it to a server, and presents an internet broadcast. It contains the Windows sender, streaming origin, web players, internet-radio integration and monitoring components.

OBS publishes RTMP to **MediaMTX on the same workstation**. The Windows application uses **FFmpeg**, stores media segments in local queues, and uploads them over HTTP/HTTPS with server acknowledgments. A Python origin and FFmpeg generate **HLS** and radio output. The Windows application is the uplink intermediary; this is not a direct OBS-to-origin RTMP pipeline.

### Suitable uses

- One-way broadcasts of conferences, talks, ceremonies, community events and organizational programmes produced in OBS.
- Classes, workshops and educational programmes where immediate conversation with the presenter is unnecessary.
- Internet radio using OBS audio or a Windows audio input, with separate audio/video controls.
- Relaying a studio or venue feed to a web server for website or VLC playback.
- Operator monitoring of ingest, capture, segment delivery, queues, errors and server-received traffic.

### Implemented features

- Loopback OBS ingest at `rtmp://127.0.0.1:1935/program`, with an empty OBS stream key.
- A WinForms sender with audio-source/delay settings, selectable segment duration, audio/video controls and optional automatic start.
- Hardware-encoder probing in Auto mode and CPU fallback under defined failure conditions; availability depends on the workstation.
- Persistent local queues, upload retries and stale-segment removal relative to the playback buffer; not unlimited recording storage.
- A configurable server buffer, **120 seconds by default**, HLS at 720p/480p/360p, and audio with a frozen image during some short video gaps.
- Remote radio start/stop commands, sender error reports and per-second audio/video/total received-byte charts.
- SHA-256 and RSA verification for Windows update packages, with Windows DPAPI protection of the saved connection key.
- Host-site PWA and Web Push components, subject to browser/OS support and configuration.

### Requirements and limits

This is a **buffered, one-way broadcasting system**. It is unsuitable for two-way calls, interactive meetings, instant remote control or sub-second latency. The default buffer, encoding and player buffering all add delay. Retry queues cannot guarantee uninterrupted playback through arbitrary network outages.

The sender targets 64-bit Windows and **.NET Framework 4.8**, with OBS for video ingest, FFmpeg and MediaMTX. The native installer build also needs Zig and Python. The supplied server integration targets Linux, Nginx, systemd, Python 3.9+, PHP, curl and FFmpeg with `libx264`. The origin defaults to `127.0.0.1:18742`.

The server installer **extends an existing ZRMM PHP website and its login/admin pages**; it is not a turnkey installer for an empty server. Adapt host-site integration, domains and paths for another deployment. A private repository does not make the deployed broadcast private: the current video page and time-limited VLC link are public; radio uses the host site's login flow.

### Getting started

1. Read the [1.2.0 setup guide](docs/WINDOWS-1.2.0.md) and download the signed installer from [Releases](https://github.com/aa70027/obs-media-relay-studio/releases/latest), or follow [Build and deployment](#build-and-deployment) to build from source.
2. Prepare the host site, then configure the Windows sender's server URL and sender key.
3. In OBS, use `Settings → Stream → Custom`, set Server to `rtmp://127.0.0.1:1935/program` and leave Stream Key empty.
4. Open the sender, start streaming in OBS manually, run the connection/input test, then start transmission. Optionally enable OBS WebSocket v5 control in both OBS and the sender; control failures do not block available media uploads.
5. Check queues, buffering and actual browser/VLC playback. Calibrate an independent audio input against a visible/audible event when necessary.

The original site-specific instructions remain in the [original Persian guide](docs/ORIGINAL-ZRMM-README.fa.md).

## العربية

### التعريف وطريقة العمل

**OBS Media Relay Studio** يستقبل الصوت والصورة من OBS على حاسوب Windows، ويجهّزهما ويرفعهما إلى الخادم لتقديم بث عبر الإنترنت. يضم المستودع برنامج الإرسال، وخدمة البث الأساسية، وصفحات المشاهدة، وتكامل الراديو وأدوات المراقبة.

يرسل OBS عبر RTMP إلى **MediaMTX على الحاسوب نفسه**. يستخدم برنامج Windows أداة **FFmpeg**، ويحفظ المقاطع في طوابير محلية، ثم يرفعها عبر HTTP/HTTPS مع تأكيد الاستلام. تنتج خدمة Python وFFmpeg على الخادم مخرجات **HLS** والراديو. يعمل برنامج Windows وسيطاً للإرسال؛ لا يتصل OBS بخادم البث الرئيسي مباشرةً عبر RTMP في هذا التصميم.

### الاستخدامات المناسبة

- البث أحادي الاتجاه للمؤتمرات والمحاضرات والمراسم والفعاليات والبرامج المؤسسية التي تُنتج في OBS.
- الدروس وورش العمل والبرامج التعليمية التي لا تحتاج إلى حوار فوري مع المقدّم.
- الراديو عبر الإنترنت باستخدام صوت OBS أو مدخل صوت Windows، مع تحكم منفصل بالصوت والصورة.
- نقل إشارة استوديو أو موقع فعالية إلى خادم ويب للمشاهدة في الموقع أو VLC.
- متابعة الإدخال والالتقاط وإرسال المقاطع والطوابير والأخطاء والبيانات المستلمة على الخادم.

### الإمكانات المنفّذة

- استقبال OBS محلياً على `rtmp://127.0.0.1:1935/program` مع ترك مفتاح البث فارغاً.
- واجهة WinForms لاختيار مصدر الصوت وتأخيره وطول المقطع والتحكم بالصوت والصورة والتشغيل التلقائي الاختياري.
- اختبار مشفّرات العتاد في وضع Auto والعودة إلى المعالج عند حالات فشل محددة؛ الدعم مرتبط بعتاد الحاسوب.
- طوابير محلية دائمة وإعادة محاولة الرفع وحذف المقاطع القديمة جداً حسب مخزن تأخير البث؛ ليست أرشيف تسجيل غير محدود.
- مخزن تأخير قابل للضبط بقيمة افتراضية **١٢٠ ثانية**، وجودات HLS ‏720p و480p و360p، واستمرار الصوت مع صورة ثابتة أثناء بعض الانقطاعات القصيرة للصورة.
- بدء الراديو وإيقافه من لوحة التحكم، وتقارير أخطاء المرسل ورسوم للبيانات المستلمة كل ثانية.
- التحقق من SHA-256 وتوقيع RSA لتحديثات Windows وحماية مفتاح الاتصال المخزّن باستخدام Windows DPAPI.
- مكونات PWA وإشعارات Web Push حسب إعدادات ودعم المتصفح ونظام التشغيل.

### المتطلبات والحدود

هذا نظام **بث أحادي الاتجاه مع تخزين مؤقت وتأخير**؛ لا يناسب مكالمات الفيديو ثنائية الاتجاه، أو الاجتماعات التفاعلية، أو التحكم الفوري، أو التأخير الأقل من ثانية. يضيف الترميز والمشغّل تأخيراً فوق المخزن الافتراضي. لا تضمن إعادة المحاولة بثاً دون انقطاع في جميع حالات انقطاع الإنترنت.

يتطلب المرسل Windows ‏64-bit و **.NET Framework 4.8**، مع OBS لإدخال الصورة وFFmpeg وMediaMTX. يحتاج بناء المثبّت الأصلي أيضاً إلى Zig وPython. يستهدف تكامل الخادم Linux مع Nginx وsystemd وPython 3.9+ وPHP وcurl وFFmpeg الداعم لـ`libx264`. تعمل الخدمة افتراضياً على `127.0.0.1:18742`.

**يعتمد مثبّت الخادم على موقع ZRMM قائم بلغة PHP وصفحات الدخول والإدارة فيه**؛ ليس مثبّتاً جاهزاً لخادم فارغ. يجب تكييف النطاقات والمسارات والتكامل عند استخدام موقع آخر. خصوصية المستودع لا تجعل البث خاصاً: صفحة الفيديو ورابط VLC المؤقت متاحان للعامة في التكامل الحالي، بينما يستخدم الراديو تسجيل الدخول للموقع.

### خطوات البدء

1. اقرأ [Build and deployment](#build-and-deployment)؛ لا يتضمن مستودع السورس هذا مثبّتات جاهزة.
2. جهّز الموقع ثم أدخل عنوان الخدمة ومفتاح الإرسال في برنامج Windows.
3. في OBS اختر `Settings → Stream → Custom`، واضبط Server على `rtmp://127.0.0.1:1935/program` واترك Stream Key فارغاً.
4. افتح المرسل، وابدأ البث في OBS يدوياً، ونفّذ اختبار الاتصال والإدخال، ثم ابدأ الإرسال. يمكن تفعيل التحكم الاختياري عبر WebSocket v5؛ فشله لا يمنع رفع الوسائط المتاحة.
5. راقب الطوابير والتأخير والمشاهدة الفعلية في المتصفح أو VLC. اضبط تزامن الصوت المستقل بحدث مرئي ومسموع عند الحاجة.

حُفظت التعليمات التشغيلية السابقة في [الدليل الفارسي الأصلي](docs/ORIGINAL-ZRMM-README.fa.md).

## Build and deployment

```text
OBS / Windows audio input
  → local MediaMTX RTMP receiver
  → Windows sender + FFmpeg + segment queues
  → HTTP/HTTPS uploads + acknowledgments
  → Nginx + Python origin + FFmpeg
  → HLS video / audio radio → browser or VLC
```

| Path | Contents |
|---|---|
| `windows/` | C# WinForms sender, updater, managed installer, native C launcher, MediaMTX settings and build/tests |
| `server/` | Python origin/traffic/push services, PHP integration, player assets, Nginx/systemd configuration and tests |
| `site/` | Website/PWA frontend and service worker |
| `docs/ORIGINAL-ZRMM-README.fa.md` | Original site-specific operational and release notes |
| `IMPORT-NOTES.json` | Snapshot scope and checks actually run |
| `SOURCE-MANIFEST.json` | File sizes and SHA-256 checksums |

### Windows build

Use Windows with the .NET Framework C# compiler. Supply your own FFmpeg, MediaMTX, Zig and Python. The existing build documents Zig **0.15.2**. These paths are examples to replace with your local paths:

```powershell
.\windows\build.ps1 `
  -FfmpegDirectory 'C:\Tools\ffmpeg\bin' `
  -MediaMtxDirectory 'C:\Tools\mediamtx' `
  -ReleaseKey 'C:\PrivateKeys\studio-release.xml' `
  -Version '1.1.3' `
  -ZigPath 'C:\Tools\zig\zig.exe' `
  -PythonPath 'C:\Tools\python\python.exe'
```

`1.1.3` is an example next build version, not a release published here. The reference desktop release found locally is **1.1.2**; server/site changes are not represented by that desktop version alone. The build outputs `dist/ZRMM-Studio-<version>-Setup.exe` and `dist/latest.json`. Continue an existing update chain with its original private signing key and a higher version. A new key belongs to a separately provisioned distribution. Private keys and third-party executables are excluded from Git.

### Server integration

Review `server/install.sh` and the original guide first. The installer modifies existing host-site PHP pages and Nginx configuration and creates a systemd service and storage. This source publication does not run the installer or modify a live site.

The host must already provide `live/radio.php`, `live/admin.php`, `live/live.php`, `live/control.php` and `index.html`. Prepare signed Windows release files in a separate directory. Example for a reviewed, compatible host:

```bash
sudo env ZRMM_SITE_DIR=/var/www/example/public_html \
  ZRMM_NGINX_SITE=/etc/nginx/sites-enabled/example \
  bash server/install.sh /absolute/path/to/windows-releases
```

Sender/control secrets are generated in `/etc/zrmm-studio.env`; `ZRMM_STUDIO_LINK_SECRET` signs playback links. Keep them outside Git. PWA/Web Push are a separate site integration; see the original guide and `server/push-requirements.txt`.

### Available checks

```bash
python server/test_controls.py
python server/test_traffic.py
python server/test_origin.py /path/to/ffmpeg /path/to/ffprobe
python server/test_push.py
node server/test_push_sw.js site/sw.js
node server/test_pwa_client.js site/pwa.js
```

Push tests need `server/push-requirements.txt`. Media tests use temporary local services/files and compatible FFmpeg/FFprobe. Windows checks are part of the Windows build. `IMPORT-NOTES.json` records which checks were actually run for this import; listing commands does not imply every integration or operating system was retested.

### Included and excluded files

The main branch contains source, configuration, documentation and tests. `.build/`, `dist/`, credentials, private keys, runtime databases, queues, recordings and logs are excluded. Signed installers are published as release assets; artifact transport parts are isolated on release branches. Original runtime names and paths remain `ZRMM`. See the version guide for deployed changes and validation.


## Windows 1.2.0 update · به‌روزرسانی ویندوز · تحديث Windows

The Windows app and installer now support فارسی / English / العربية, signed updates from GitHub Releases and a configurable server, optional Windows notifications, configurable OBS WebSocket control, web start/stop integration, fixed 1080p and unchanged video forwarding. Server HLS also includes 1080p. See [the complete three-language setup and release guide](docs/WINDOWS-1.2.0.md).

نسخهٔ ۱.۲.۰ شامل هر ده مورد آپدیت درخواستی است. راهنمای اتصال OBS، انتخاب زبان، آپدیت مخزن خصوصی و تفاوت کیفیت ثابت، Auto و «بدون تغییر» در [راهنمای نسخه](docs/WINDOWS-1.2.0.md) آمده است. نصب‌کننده و latest.json امضاشده در بخش Releases منتشر می‌شوند.

يدعم الإصدار 1.2.0 اللغات الثلاث وتحديثات GitHub والخادم والتحكم بـ OBS عبر WebSocket وأوامر الويب وخياري 1080p و«بدون تغيير». راجع [دليل الإصدار](docs/WINDOWS-1.2.0.md).

## Server automatic recording archive

Configure continuous-session recording, protected finalized files, role visibility and separate MP4/M4A playback and downloads. See [Recording archive](docs/RECORDING-ARCHIVE.md) for installation, defaults and verification. Existing Windows clients need no update.

## Windows 1.3.13: second-camera and history fixes

Camera snapshots now include the same-origin Referer required by the second camera. Native-PDO history phrase filtering uses distinct bound parameters. See [1.3.13 notes](docs/WINDOWS-1.3.13.md).

## Windows 1.3.14: requested main-input preview

The General device picture follows the Windows home-page input preview. Low-volume JPEGs are uploaded only for authenticated viewer requests. Photo cameras remain independent. See [1.3.14 notes](docs/WINDOWS-1.3.14.md).

## Archive library and modern live notifications

Compact icon-based archive table, protected finalization and explicit deletion, folders and tag pages; independent Radar quality switches; expanded user-event history filters; modern Windows playout start notifications. See [deployment and verification notes](docs/ARCHIVE-LIBRARY-UPDATE.md).
