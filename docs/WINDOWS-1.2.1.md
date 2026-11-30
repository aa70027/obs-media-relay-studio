# ZRMM Studio 1.2.1

## فارسی

در تنظیمات کیفیت تصویر، گزینهٔ **خودکار تا 1080p** اضافه شد. این حالت از 1080p شروع می‌کند، هنگام کندی ارسال یا اولویت صف صدا به 720p، 480p و 360p کاهش می‌یابد و پس از تشخیص ظرفیت کافی و پایداری ارسال به‌تدریج تا 1080p بازمی‌گردد. برای ارتقا از 720p به 1080p، ظرفیت تخمینی آپلود باید علاوه بر بیت‌ریت تصویر و صدا حاشیهٔ کافی داشته باشد و صف‌ها سبک باشند.

گزینهٔ قبلی **خودکار تا 720p**، کیفیت‌های ثابت و «بدون تغییر» حفظ شده‌اند. انتخاب قبلی کاربر خودبه‌خود عوض نمی‌شود. گزینهٔ جدید در تنظیمات با مقدار `Auto1080` ذخیره می‌شود و به سه زبان ترجمه شده است. این تغییر در فرستنده است و کیفیت OBS را تغییر نمی‌دهد. برای استفاده، نسخهٔ 1.2.1 را نصب کنید و در Settings → Video quality گزینهٔ جدید را انتخاب و ذخیره کنید.

## English

Video quality settings now include **Automatic up to 1080p**. It starts at 1080p, reduces quality through 720p/480p/360p during upload congestion or audio-priority backlog, and gradually recovers to 1080p when upload capacity and queues permit. The existing automatic mode remains capped at 720p. Fixed profiles, unchanged forwarding and previously saved selections retain their behavior. The new value `Auto1080` is persisted and localized in all three languages. This controls the Windows encoder, not OBS settings.

## العربية

أُضيف خيار **تلقائي حتى 1080p** إلى إعدادات جودة الفيديو. يبدأ بجودة 1080p ويخفضها إلى 720p ثم 480p ثم 360p عند ازدحام الرفع أو إعطاء الأولوية للصوت، ويستعيد الجودة تدريجيًا عند توفر سرعة كافية وانخفاض قوائم الانتظار. يبقى الخيار التلقائي السابق محدودًا بـ 720p، وتُحفظ الجودات الثابتة وخيار «بدون تغيير» والاختيارات السابقة. تُحفظ القيمة الجديدة باسم `Auto1080` وتتوفر باللغات الثلاث. يتحكم هذا التغيير في مُرمّز Windows ولا يغيّر إعدادات OBS.

## Validation

The build now gates signing on adaptive-quality regression checks: configuration round-trip; 1080p initial profile and encoder arguments; congestion down to 360p; recovery to 1080p with an upper bound; audio-priority reduction and queue/headroom restrictions; the existing 720p ceiling; unchanged/fixed-mode preservation; and English/Arabic labels. Existing trilingual startup, icon and native-installer integrity checks remain required.

Published as [v1.2.1](https://github.com/aa70027/obs-media-relay-studio/releases/tag/v1.2.1) after the [signed-release workflow](https://github.com/aa70027/obs-media-relay-studio/actions/runs/46507340424) passed. Installer SHA-256: `bc11207a4b38e41955483882a8a3d2a955aa1f0838681c566790ecc49f4c96ce` (70,433,280 bytes). Existing selections are preserved; select the new automatic mode explicitly after updating.
