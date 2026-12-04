# ZRMM Studio 1.3.1

- Choose the installation folder and optionally create a desktop shortcut. Both choices survive updates.
- Keep one authenticated OBS WebSocket session for status and stream commands, eliminating polling-triggered disconnect notifications.
- Show live OBS input status and update the latest local preview every five seconds while capture/upload is stopped. Preserve the last picture after input loss.
- Retry short Windows sharing locks when moving a completed segment into the upload queue.
- Use AAC-sized audio processing frames so level metering does not introduce quarter-second segment-boundary gaps.
- Fit captured audio to a shared AAC frame grid at the origin, preserve pitch, remove duplicated encoder priming and retain timestamps during muxing to prevent inter-segment sound gaps.
- Improve origin rendition processing with bounded CPU-scaled encoding threads and single final-frame JPEG extraction, retaining bitrates, quality levels and buffer settings.
- Retain optional OBS control, independent audio/video operation, three languages and publisher-signed online updates.

مسیر نصب قابل انتخاب، میان‌بر اختیاری، اتصال پایدار WebSocket و پیش‌نمایش مستقل OBS اضافه شد. قفل کوتاه فایل ویندوز باعث کنار گذاشتن قطعه نمی‌شود.
مجلد تثبيت قابل للاختيار واختصار اختياري واتصال OBS مستمر ومعاينة مستقلة.

Validation includes real installation/uninstallation/reinstallation, a real Windows file-sharing lock, persistent OBS v5 sessions and web commands, trilingual UI/installer rendering, real RTMP preview before upload, original/1080p capture, channel isolation, and server freeze/recovery and transport-continuity checks. See docs/WINDOWS-1.3.1.md for deployment live-test results.
