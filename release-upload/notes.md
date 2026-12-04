# ZRMM Studio 1.3.0 — Broadcast workspace

- Redesigned three-language dashboard with six independent status cards, video preview, per-track details and recent events.
- Seven settings categories in a side navigation panel; save, test and update actions stay in a fixed footer.
- OBS WebSocket control is optional and disabled by default for new installations. Its failures never block local/web sender commands or available media uploads.
- Independent audio-only and video-only operation. A missing OBS picture or occupied RTMP port does not stop independent microphone/sound-card audio.
- Actual listener readiness, fresh video input, WebSocket connectivity and authenticated server/upload acknowledgments are shown separately.
- Owned receiver/capture processes are cleaned up on sender termination; foreign port owners are reported and never stopped.
- Retains signed online updates, existing settings, adaptive quality up to 1080p and unchanged video forwarding.

رابط جدید، تنظیمات بخش‌بندی‌شده با ذخیرهٔ ثابت، WebSocket اختیاری و ارسال مستقل صدا و تصویر. برای تداوم صدا بدون تصویر OBS، منبع صوتی مستقل انتخاب کنید.
واجهة جديدة وإعدادات مقسمة وحفظ ثابت وتحكم OBS اختياري ورفع مستقل للصوت والصورة.

Validation: real FFmpeg encoding/uploads for four channel/failure scenarios; real RTMP original/1080p ingest; OBS v5 authentication and web commands; forced process cleanup; three-language UI/installer rendering, adaptive-quality and installer-integrity checks. Physical operator hardware was not tested.

Local RTMP port must match the port in the OBS destination URL. WebSocket uses a separate port. See docs/WINDOWS-1.3.0.md.
