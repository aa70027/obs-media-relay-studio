# Automatic recording archive

Settings: `/live/control.php?tab=settings&settings_tab=recordings` (main administrator).
Archive: `/live/recordings.php` (authenticated, role access controlled in settings).

Each continuous receiving session is one recording. The configurable maximum is initially 60 minutes;
splits follow incoming segment boundaries. An interruption of 30 seconds closes the session; this
threshold is configurable. Capture starts with newly received media, without importing older manual
recordings. Choose either the Windows Studio stream or the legacy device stream as the archive source.

Defaults: automatic recording enabled, latest five temporary files retained, latest three visible
temporary files eligible for regular viewers, regular viewers disabled, subadministrator viewing enabled,
subadministrator management disabled. Main administrators always have access. Global access switches
also protect direct playback and download URLs. Per-file visibility applies to regular viewers.

Finalization protects a file from automatic deletion. Administrators may enter its title, declared
finalization date/time (Tehran) and person. The authenticated operator and actual operation time are
recorded separately in an audit trail. Returning a finalized file to temporary status may make it
eligible for immediate retention cleanup. Finalized files do not consume the temporary retention quota;
an active session does count toward that quota, and is never deleted while receiving or converting.

Media is retained immediately as hardlinks to accepted incoming segments. Normal completion reuses
the existing normalized 1080 live output and remuxes it into a seekable MP4 (video and audio) plus M4A
(audio only), using stream copy and faststart. Files become available when the session closes and live
output preparation catches up with the existing buffer. Audio-only sessions produce M4A. If normal
live output is unavailable, the worker can rebuild from retained receipts with a low priority two-thread
encoder; failed rebuilds retain receipts and can be retried from the archive UI. This exceptional path
does consume additional CPU. The normal remux path avoids a second video encode.

Archive metadata is in `/var/lib/zrmm-recordings/archive.sqlite3`; private receipts in `raw/`; completed
media in `media/`. The service reserves at least 2 GiB free before accepting archive receipts, reports
archive errors separately, and does not reject a live upload because archive storage failed. Monitor
free disk space, especially when keeping many finalized recordings. The old manual recorder and its
Nextcloud files are not included in this archive's deletion policy. Back up the entire archive root to
preserve both finalized media and metadata.

Installation for an existing 1.3.12 server:

```bash
sudo bash server/install-recordings.sh
```

This creates a root-only backup, validates Python/PHP/nginx, installs restricted storage and a service
write-path exception, restarts the origin and reloads nginx/PHP-FPM. No Windows application release or
update manifest changes are required. The generic site patch preserves deployment-specific credentials.
The nginx internal location serves authorized media through X-Accel-Redirect, with byte ranges for
browser seeking; direct requests to the storage location return 404. Deployment PHP sessions determine
the actor; browser-supplied actor fields are ignored. Mutations require the session CSRF token.

Verification (isolated temporary storage, synthetic plain video and silence):

```bash
cd server
python3 -m unittest -v test_recordings
```

For rollback, restore `origin/studio.py`, the original files in `live/`, and `nginx.conf` from the backup
printed by the installer. Remove the archive service drop-in and nginx include if they were newly added,
then daemon-reload, validate nginx and restart/reload the services. Preserve `/var/lib/zrmm-recordings`
when rolling back; it contains the recordings and finalization history.
