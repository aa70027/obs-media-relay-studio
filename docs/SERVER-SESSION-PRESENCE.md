# Persistent login and independent visit statistics

Logins last 30 days per browser, independently of other browsers using the same account. Existing valid sessions acquire a persistent token on their next request. Legacy remembered cookies are migrated without another OTP, preserving their remaining validity. Restoring a remembered login does not extend its original deadline. PHP session cleanup and browser restarts can recreate the short-lived server session from the persistent token. Explicit logout revokes that browser's token and suppresses immediate trusted-IP/device re-entry until the next explicit login; other browsers keep their own valid logins. Account activation and role permissions are still checked on every authenticated request.

`web_login_tokens` stores a selector, a verifier hash and an absolute Unix expiry. Cookies use Secure, HttpOnly and SameSite=Lax. Secure is explicit because HTTPS terminates upstream of PHP on this site. No plaintext login verifier is stored in the database. Existing trusted-IP and whitelisted-device configuration is preserved. Ordinary sessions expire after 30 days; separately configured trusted automatic-login mechanisms retain their existing purpose.

`users.last_seen_at` records actual visits in Tehran local time. It is separate from `last_login_at`, which remains an authentication timestamp. Page visits update presence, and an authenticated heartbeat updates it every minute while a page is visible or a media element is playing. Hidden idle pages, generic API polling, downloads and snapshot requests do not create visits. Writes are throttled to one per minute per session. A page restored from the browser back/forward cache restarts its heartbeat.

An active account is online when:

```
max(Tehran midnight today, now minus 6 hours) <= last_seen_at <= now
```

At 01:00, a visit at 23:59 yesterday is excluded. At 15:00, the cutoff is 09:00 today. Future timestamps and disabled accounts are excluded. There is no midnight job: the query computes its daily cutoff on each request. Earlier login dates are not copied into visit dates, because they cannot establish actual visits.

Legacy header counts and user-list highlights now use visits rather than logins. User management shows a last-visit date and online/offline indicator and refreshes the list once per minute when visible. The static radio page also has the authenticated heartbeat. The aggregate count is available to signed-in visitors; other users' dates remain behind user-management permissions. Heartbeat requests require a custom same-origin header and reject unexpected origins.

Install with `sudo bash server/install-session-presence.sh`. This backs up changed files, patches fresh private site sources, initializes the additive schema, installs assets and reloads PHP-FPM. It does not restart the streaming origin or publish site credentials. Keep the existing site backups when rolling back; no destructive database rollback is required.

Validation: 38 PHP/database checks cover daily and six-hour cutoffs, independent browsers, expiry, logout revocation, disabled users, old-cookie migration and visit/login independence. Authenticated HTTPS checks additionally cover actual cookie attributes, restoration without a PHP session cookie, normal-role playback/archive access, rejected cross-origin heartbeats, visit-free API polling, protected user lists and separate browser logout. QA-only users and their tokens are deleted after testing.

PHP behavior references: [cookie options](https://www.php.net/manual/en/function.setcookie.php), [session configuration](https://www.php.net/manual/en/session.configuration.php).
