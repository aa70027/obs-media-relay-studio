# Archive library, independent status cards and modern live notifications

The archive at `/live/recordings.php` now uses a compact responsive table with
date grouping, search, status filters, sorting and 25/50/100-row pagination. SVG
action buttons have Persian accessible names and hover/focus tooltips. Playback
and downloads remain separate for video/audio and audio only. Managers can finalize
a temporary recording, edit finalization metadata, return it to temporary status,
change regular-viewer visibility and explicitly delete a completed recording.
Active receiving/conversion cannot be deleted. Permanent deletion removes the
archive-owned video, audio and raw links; it never removes the live spool input.

Folders and tags are SQLite metadata, independent of media filenames. A recording
belongs to one folder and can have up to twelve tags. Managers can create, rename
and remove folders/tags. Removing a folder or a file's membership never deletes its
media. Removing a global tag removes its memberships only. Organizing a temporary
recording does not exempt it from retention: finalization provides that protection.
Each tag has a stable page URL, `/live/recordings.php?tag=<id>`; folders use `?folder=<id>`.
All pages, collection counts and direct media requests retain the original role,
global/per-file visibility and regular-viewer recent-file rules. Empty/hidden
collections are not disclosed to regular viewers. Mutations require CSRF and a
server-derived authenticated actor. Archive events are mirrored into site history.

Radar destination settings now present independent `quality_studio` and
`quality_live` switches within the quality group. Existing settings are inherited
from the former `quality` switch until each child is explicitly saved. Toggling
one child never modifies the other. Status boxes are rendered in both Radar and
Monitoring, using the existing shared status polling response. The live OBS state
includes the client's `active` status; disabled boxes stay hidden.

History's section selector includes all stored sections plus user creation,
editing, activation, deactivation, deletion, role changes and all user events.
Filters recognize both newly explicit activation actions and historical toggle/edit
records, including structured before/after values. Invalid JSON is guarded and
native-PDO parameters remain unique; no emulated prepares or user-record migration
is required.

The push daemon now observes the Windows-origin `/api/status` and announces only
fresh, available buffered playout from the modern system. Legacy playlists cannot
trigger notifications. Two successful observations confirm a start; brief gaps do
not spam starts. Changing the monitored source establishes a new baseline rather
than announcing an already-running program. Existing subscriptions, VAPID keys,
opt-in/opt-out, retry rules and start-only payload/click destination are retained.
Modern live and archive pages load the existing PWA registration/permission UI.
Native browser permission remains user-controlled. Tests do not send fake starts
or test notifications to existing subscribers.

For an existing configured deployment, run `sudo bash server/install-archive-ui.sh`.
It backs up affected files and both SQLite databases outside the web root, patches
the current site without publishing deployment credentials, validates source and
restarts the origin/push daemons and PHP-FPM. Windows client binaries and online
update manifests are unchanged.

Validation includes seven isolated archive tests with real MP4/M4A remux/rebuild,
metadata/ACL/retention/deletion lifecycle, native-PDO event filters against synthetic
rows, Web Push encryption interoperability with mocked transport, real transition
and source-migration tests, service-worker display/click checks, browser table and
dialog interactions, and authenticated production checks of pages, one independent
quality toggle (restored), collections, finalization, ranged playback/download and
deletion of test-only media. Existing recordings and user accounts are not altered
by the acceptance fixtures.
