# ZRMM Studio 1.3.14

- General device image now matches the main input preview shown in the Windows home page, independently of photo cameras.
- Reuse the current selected-source preview and compress a copy only when the website requests it; cap JPEGs at 30 KiB and avoid periodic image uploads or extra video streams.
- Coalesce concurrent viewers, reuse fresh images briefly, and reject unsolicited, stale, oversized or wrong-source uploads. Source edits, switches and client restarts invalidate the previous image.
- Refresh the General image while visible, avoid overlapping requests, and open the same low-volume input preview on click. Photo camera pages stay independent.
- Verified exact main-preview pixels through the real Windows form and authenticated origin, no unsolicited uploads, source/cache invalidation, existing camera/settings lifecycle and signed native installer checks.

تصویر دستگاه در تب کلیات از پیش‌نمایش ورودی اصلی نرم‌افزار ویندوزی دریافت می‌شود؛ کم‌حجم و فقط هنگام درخواست سایت. برای فعال شدن این قابلیت، کلاینت را به ۱.۳.۱۴ آپدیت کنید و پیش‌نمایش زندهٔ سورس را فعال نگه دارید.
