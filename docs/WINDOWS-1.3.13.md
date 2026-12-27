# ZRMM Studio 1.3.13

## Camera snapshots

The Windows snapshot client now sends a same-origin `Referer` pointing to
`/index.html?lang=en`, derived from each configured camera URL. The physical second
camera rejects a snapshot with HTTP 403 before issuing an authentication challenge
when this header is missing. With the header, its existing credentials successfully
negotiate Digest authentication and retrieve a JPEG. Camera addresses and credentials
remain configurable; no fixed IP, credential change or camera security change is needed.

The server's authenticated full-resolution snapshot proxy sends the same header.
The `camera-second-image.php` compatibility route now defaults to the compressed
Windows snapshot, while `?original=1` explicitly requests the full-resolution image.
Both cameras continue independent local capture, the 30-KiB compressed image limit,
and upload only in response to a server request. Install Windows 1.3.13 to activate
the second camera's compressed preview; the website fix alone cannot change an
already running older Windows binary.

## History search

Filtering history by a phrase previously reused the named `:q` PDO parameter in
three SQL expressions. Native MySQL prepares reject repeated named parameters with
`SQLSTATE[HY093]: Invalid parameter number`, producing an HTTP 500 response. The
query now binds separate `q_action`, `q_target` and `q_details` parameters to the same
search phrase in both the count and paginated result query. Native prepares, bound
values, actor/scope filters, sorting and pagination are preserved.

## Deployment and verification

For the website hotfix only, run `sudo bash server/install1313.sh` on the existing
deployment. It backs up the affected files outside the web root, patches the current
helpers without publishing deployment credentials, validates PHP and reloads PHP-FPM.
The standard full installer includes this fix as well.

Validation:

- Actual Windows camera/policy integration against an HTTP camera fixture that
  returns 403 without the expected per-camera Referer: JPEG preparation, 30-KiB
  cap, independent slow camera, authenticated on-demand relay, server/client
  settings switching and real FFmpeg sender restart.
- Publisher-signed Windows installer: Persian/English/Arabic startup, adaptive
  quality, upload priority settings, native launcher and damaged-payload rejection.
- Twenty native-PDO searches against the configured database: Persian text,
  quote/injection-shaped input, LIKE wildcards, combined filters, result counts,
  descending ordering and pagination.
- Production HTTP checks of six filtered history pages and authenticated original
  JPEG retrieval from the physical second camera.

No database migration or changes to recorded media are required. Online updates
retain the existing publisher key and background download/install behavior.
