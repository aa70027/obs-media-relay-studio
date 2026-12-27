# ZRMM Studio 1.3.14: requested main-input previews

The General tab's device picture now comes from the main input preview shown in
the Windows application's home page. It uses the selected enabled video source
(OBS, network, camera/capture device or screen), with that source's live preview
enabled. Photo cameras retain their independent configuration and snapshot page.

The client reuses the existing preview frame and compresses a copy only when the
server requests it. It does not start another stream, capture the desktop UI, or
upload preview frames periodically. JPEG responses are limited to 30 KiB. The
website's visible General page requests a picture every five seconds, with no
overlapping image requests; hidden pages stop requesting images. Clicking the
picture opens the same low-volume input preview in a separate tab.

Viewer requests for the same connected client and source are coalesced, with a
five-second response cache. Uploads require an outstanding authenticated request,
matching client/source identity and a fresh frame; unsolicited, stale or oversized
images are rejected. Source selection/definition changes, preview disablement and
client restarts invalidate the previous source identity and cached image. Camera
and input-preview queues/caches are separate, including their authentication checks.

The server uses the existing outbound Windows agent channel; no inbound Windows
port, NAT change or camera connection from the server is needed. A source must
have its live-preview checkbox enabled and an available input frame. Older clients
produce an explicit unavailable response rather than falling back to a photo camera.
Install Windows 1.3.14 to supply the new General input image.

Deployment on an existing installation: `sudo bash server/install1314.sh`.
The installer backs up the current control page and origin module outside the web
root, patches the General image/refresh/link only, validates PHP/Python, restarts the
origin and reloads PHP-FPM. Camera snapshot routes and existing archive settings are
preserved. The main installer also includes the change.

Validation uses the actual Windows form and authenticated HTTP origin. A distinct
red input preview is relayed separately from a noise-pattern camera snapshot and
its received center pixel is checked against the main input. Tests also cover no
uploads without viewers, 30-KiB JPEG output, disabled/edited sources, concurrent
viewers, credentials, freshness and source binding, cache invalidation and existing
camera/policy/sender lifecycle. The signed native installer retains startup, quality,
upload policy and corrupted-package verification.
