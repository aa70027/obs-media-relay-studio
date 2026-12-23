# ZRMM Studio 1.3.11

## تنظیمات صف و نگهداری تصویر

در تنظیمات «صدا» گزینهٔ «توقف آپلود تصویر برای اولویت صدا» و دو آستانه اضافه شده‌اند. با فعال بودن گزینه، رسیدن صف صدا به آستانهٔ توقف، آپلود تصویر را مکث می‌دهد؛ با کاهش صف به آستانهٔ شروع مجدد یا کمتر، تصویر از سر گرفته می‌شود. آستانهٔ شروع مجدد باید کمتر از آستانهٔ توقف باشد. خاموش کردن گزینه، توقف و لغو آپلود تصویر برای صدا را غیرفعال می‌کند؛ ضبط صدا و تصویر طبق تنظیمات کانال‌ها ادامه دارد.

مقادیر پیش‌فرض حفظ شده‌اند: گزینه فعال، توقف با ۳ قطعهٔ صدا، شروع مجدد با حداکثر ۱ قطعه. آستانهٔ توقف بین ۱ تا ۱۰۰۰۰ و آستانهٔ شروع مجدد از صفر تا یک عدد کمتر از آستانهٔ توقف قابل انتخاب است.

در تنظیمات «تصویر»، «نگهداری تصویر پس از بافر (ثانیه)» از صفر تا ۳۶۰۰ ثانیه قابل تنظیم است؛ پیش‌فرض ۳۰ ثانیه است. این مقدار به بافر سرور اضافه می‌شود تا مهلت نگهداری در صف و آپلود تعیین شود. سرور مقدار را از هدر `X-Video-Retention` دریافت می‌کند؛ فرستنده‌های قدیمی همچنان از ۳۰ ثانیه استفاده می‌کنند. این گزینه زمان پخش را عقب نمی‌برد و قطعه‌های مربوط به زمان‌های منتشرشده دوباره وارد پخش نمی‌شوند. سیاست بایگانی صدای دیررس تغییر نکرده است.

برای تغییر و ذخیرهٔ تنظیمات ابتدا ضبط و ارسال را متوقف کنید.

## آپدیت در پس‌زمینه

برنامه هنگام اجرا، بدون منتظر نگه داشتن راه‌اندازی ضبط، وجود نسخهٔ جدید را بررسی می‌کند. فایل نصب حتی در زمان ضبط و ارسال دانلود می‌شود؛ امضای ناشر و هش کامل آن پیش از آماده شدن بررسی می‌شوند. وضعیت در بخش «به‌روزرسانی» نمایش داده می‌شود. خطای بررسی یا دانلود پنج دقیقه بعد دوباره امتحان می‌شود.

فایل آماده و فهرست امضاشده در پوشهٔ داده‌های کاربر حفظ می‌شوند؛ توکن و نشانی موقت دانلود در نشانگر آماده بودن ذخیره نمی‌شوند. نسخهٔ آماده در اجرای بعدی بدون دانلود مجدد و پیش از شروع خودکار ضبط نصب می‌شود. تکمیل دانلود خودکار در حالت بیکار به‌تنهایی برنامه را نمی‌بندد؛ نصب پس از «توقف» کامل یا اجرای بعدی انجام می‌شود. «مکث» نصب را فعال نمی‌کند. اگر دانلود هنگام توقف هنوز تمام نشده باشد، پس از آماده شدن نصب انجام می‌شود، مگر اینکه کاربر دوباره ضبط را شروع کرده باشد.

نصب و اجرای مجدد در پس‌زمینه انجام می‌شوند. پس از نصب به دلیل توقف دستی، برنامه در کنار ساعت و بدون شروع مجدد خودکار ضبط باز می‌شود. شروع خودکار در راه‌اندازی از کنار ساعت، مطابق تنظیم قبلی حفظ می‌شود. پیش از اجرای نصب‌کننده، بیکار بودن فرستنده و هش فایل دوباره بررسی می‌شوند. خرابی فایل باعث بسته شدن برنامه نمی‌شود. نشانگر نصب پیش از اجرا مصرف می‌شود تا شکست نصب و باز شدن نسخهٔ قبلی چرخهٔ نصب مکرر ایجاد نکند؛ فایل معتبر برای آماده‌سازی مجدد باقی می‌ماند.

این رفتار جدید پس از نصب نسخهٔ ۱.۳.۱۱ روی فرستندهٔ ویندوزی فعال می‌شود.

## Validation

- Build checks: Persian/English/Arabic translation coverage; localized application and installer startup; existing adaptive quality behavior; default, persistent and configurable upload policy; native launcher startup and damaged-payload rejection.
- `windows/test_upload_policy.py`: actual uploader requests, custom retention header/deadline, concurrent archived-audio behavior with priority enabled and disabled.
- `windows/test_background_update.py`: authenticated slow download while sender workers are active, responsive Windows event loop, deferred installation guards, offline reuse across processes, corruption rejection/recovery and consumed-install marker behavior. It never installs into the user's application directory.
- `server/test_video_retention.py`: actual isolated HTTP origin, backward-compatible 30-second default, custom/zero limits, invalid-input rejection and unchanged late-audio archival.

Background-update tests use an existing publisher-signed installer fixture. Production installation still requires an initial upgrade from an older client.
