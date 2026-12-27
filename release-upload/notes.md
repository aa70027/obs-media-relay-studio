# ZRMM Studio 1.3.13

- Fix second-camera snapshots rejected with HTTP 403 by sending the camera-origin Referer before authentication. Preserve per-camera credentials, the 30-KiB cap, independent capture and on-demand upload.
- Fix full-resolution website snapshots from the second camera and use compressed images by default on its compatibility route.
- Fix HTTP 500 when filtering history by a phrase: use distinct native-PDO bindings for action, target and details, preserving combined filters and pagination.
- Verified strict-Referer Windows camera transfer, 20 native-PDO searches, six production history filters and original snapshots from the physical second camera.
- Keep the existing publisher key and background online updates. Install Windows 1.3.13 for the compressed second-camera preview; website history and original-image fixes are already deployed.

اصلاح دریافت عکس دوربین دوم و خطای ۵۰۰ جست‌وجوی سوابق. برای فعال شدن عکس کم‌حجم دوربین دوم، کلاینت ویندوزی را به ۱.۳.۱۳ به‌روز کنید.
