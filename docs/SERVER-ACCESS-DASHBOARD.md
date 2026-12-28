# Archive bulk actions, dashboard views and role permissions

This server update adds multi-file archive operations, tile/table dashboard views and server-enforced role permissions. The Windows application remains at 1.3.14; these features do not require a new Windows installer.

## Site behavior

- Archive managers can select individual files or the current page, then delete, move to a folder, remove from a folder, add tags or remove tags. Selections survive list refreshes and pagination. Each request is limited to 200 files. Tag addition/removal preserves unrelated tags. All selected files are checked inside one transaction; an active recording or missing file rejects the entire deletion batch. Permanent deletion requires explicit confirmation, including finalized files.
- Radar retains its existing tiles and adds a live table with colored status indicators and detail navigation. Credit has the same view selector. The choice is saved separately for each tab in browser storage. Tables adapt to narrow screens.
- The three Hakam/Asiatech link cards have independent display switches in Radar destination management. These flags control site visibility, not the diagnostic systemd workers.
- The recording/upload status section appears at the bottom of Radar. The logged-in systems list starts collapsed and opens on demand.
- General continues displaying the small Windows main-input preview. Clicking it opens `snapshot.php`, the existing two-camera gallery; its thumbnails are fetched on demand from Windows and each thumbnail opens the original image for that camera. Both the initial link and its periodic timestamp update use the gallery URL. Auto-refresh still runs every 10 seconds for up to 30 minutes. `server/install-general-camera-link.sh` restores this navigation on existing deployments without restarting the streaming origin; the 1.3.14 installer also preserves it.

## Roles and users

`/live/access.php` lists roles, their permissions and members. `/live/access.php?view=users` creates, edits, deletes and assigns roles to users. The existing main-administrator page remains available for protected owner accounts.

Seventeen scopes support denied, view and edit. Edit includes view. Scope checks run on the server for page requests, read APIs and mutations; form tab spoofing cannot borrow another section's permission. Read-only accounts retain search/filter and inventory-reading controls.

Four fixed legacy roles provide initial account permissions. Create a custom role for different permissions. One role is assigned to each account. Role permissions are authoritative for archive access for both base and custom roles: an ordinary user with Archive View can open it even if the old `show_users` setting was false. Ordinary viewers land on live playback after login. Archive readers still see only visible ready files within the configured recent-file limit, plus visible finalized files; archive editors manage the full archive. Recording settings have independent view/edit permissions. Old global viewer/subadministrator switches are retained only for trusted legacy callers that do not send scoped permissions and are hidden in the new web settings form.

Main administrators retain full access. Delegated managers cannot assign or edit permissions exceeding their own permissions, modify owner accounts, or change/delete the role used by their current session. Deleting a role with members requires a replacement and moves its members in the same transaction. Permissions are resolved on each request; changes take effect without re-login.

Source controls are inside General, so granting Sources also requires viewing General. Login systems are inside Settings, so granting Sessions requires viewing Settings. Client settings and recording settings can be granted independently through their dedicated settings subtabs.

## Deployment and validation

Run `sudo bash server/install-access-dashboard.sh` from an authorized checkout on the existing server. The installer backs up changed site/origin files and the archive database, patches fresh private site files, lints PHP, seeds access tables, installs assets and reloads the required services. It never publishes private site configuration. The role code join uses binary comparison to interoperate with differing legacy MySQL collations.

Validation includes 66 route/permission assertions, 11 archive lifecycle/media tests with FFmpeg on the server, and authenticated acceptance checks of role CRUD, members, assignment, live revocation, read-only mutations, CSRF, permission ceilings, independent link switches and atomic archive bulk operations. Regression coverage includes an ordinary base-role archive grant with old global visibility disabled, hidden-file protection and the live-playback landing page. Temporary QA accounts, roles, collections, sessions and archive fixtures are removed after the checks. Browser checks cover selection controls, the folder dialog, Radar tables and Credit at mobile width.
