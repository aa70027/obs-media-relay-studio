# ZRMM Studio 1.3.2

- Launch closed OBS minimized to the tray, with a configurable executable path and no duplicate instance. WebSocket control remains optional.
- Migrate retained logs and pending error reports into the log subfolder. Add durable Clear History without clearing server records.
- Replace the 0.8-second deviation check with a positive-only maximum excess of three times the target. For a five-second target, accept positive durations up to twenty seconds.
- Persist and upload precise real start and duration. Retain the initial segment and valid short/long segments.
- Assemble overlapping media intervals into regular playback slots without stretching timed audio, losing file tails or replaying stale video. Freeze only where video is actually missing and resume at the corresponding current audio time.
- Encode HLS renditions directly with bounded CPU-scaled decoding and filter threads; retain configured bitrates and the 120-second default buffer.
- Preserve existing installation choices, three languages, independent tracks, persistent OBS sessions, preview and signed online updates.

اجرای پس‌زمینهٔ OBS، مدیریت و پاک‌کردن لاگ‌ها و زمان‌بندی واقعی قطعه‌های کوتاه و بلند اضافه شد. برای تنظیم ۵ ثانیه، قطعهٔ سالم تا ۲۰ ثانیه پذیرفته می‌شود.
تشغيل OBS في الخلفية وإدارة السجلات وتوقيت المقاطع الفعلي. للمقطع المستهدف بخمس ثوانٍ تُقبل مدة موجبة حتى عشرين ثانية.

Validation: Windows installer/application construction in three languages, native setup integrity, duration boundaries, durable log clearing and migration, real RTMP original/1080p upload, and real FFmpeg timeline/freeze/recovery/packet-continuity tests on Windows and Linux. See docs/WINDOWS-1.3.2.md.
