# Eclipse Owner Center — beta tester manager

Server-only update. Your existing desktop Owner Center will load the new layout after deployment and reload. No new desktop executable or authentication changes are required.

## Deploy safely

1. In Cloudflare, open Workers & Pages, select the existing `eclipse-owner` Worker, and save a backup of its current source. Preserve its existing Zero Trust Access application and owner-only policy. Keep the existing DB binding and `ACCESS_TEAM_DOMAIN`, `ACCESS_AUD`, and `OWNER_EMAIL` variables unchanged.
2. In the existing licensing D1 database (the one bound as `DB`), run `licensing/owner-tester-history.sql` using the D1 SQL console or Wrangler. This additive migration creates two tables and triggers; it does not change or delete existing licenses. It can be rerun. If omitted, the tester list still works but history is unavailable.
3. Replace the existing Worker source with `owner/eclipse-owner.mjs` and deploy. This is a single ES module with embedded UI. Open the desktop Owner Center and click Reload. Confirm your own account is still authenticated, and existing licenses display correctly.
4. Preferred Diagnostics setup: on `eclipse-diagnostics`, add secret `OWNER_REPORT_ACCESS` containing a JSON object with the owner's existing `ACCESS_TEAM_DOMAIN`, `ACCESS_AUD` and `OWNER_EMAIL` values. The receiver independently verifies the signed owner Access assertion on all private read service-binding request requests. Deploy `diagnostics/eclipse-diagnostics-owner-worker.mjs` to that Worker, retaining its existing secrets and Access policy; default HTTP report ingestion remains unchanged. On `eclipse-owner`, add a Service binding named `DIAGNOSTIC_READER` targeting `eclipse-diagnostics`. Report reads use the receiver's existing GitHub credential, expose only two read-only operations, and have no public HTTP route.
   
   Independent-token fallback: create a fine-grained GitHub personal access token for **only** the private `xloloz/EclipseDiagnostics` repository with Issues: Read-only and implicit Metadata: Read-only. Choose a suitable expiration. In the owner Worker's Settings > Variables and Secrets, add `REPORT_REPO` as plain text set to `xloloz/EclipseDiagnostics` and `REPORT_READ_TOKEN` as a **secret** containing the token. Deploy the settings. Do not paste the token into chat, the source, or the desktop app. The existing receiver does not need updates.
5. Reload the desktop page, select Diagnostics and open a report. If the token expires or the repository is inaccessible, the page will not disclose reports; the license manager continues to work.

## Behavior

- Search/filter testers, page through six licenses, see expiry and linked-device state, create a license and copy its one-time key, rename, renew, reset, or revoke.
- History starts only after the additive migration; last verified is the latest observed verified activation/check (writes throttled to five minutes per license). It is not live presence. Existing device bindings and old licenses remain intact. Offline authorization may remain valid until its existing lease expires when a device is reset or a license is revoked.
- Diagnostics are read-only and anonymous. No attempt is made to associate reports with individual testers. Only matching Eclipse report issues in the private repository are returned. GitHub credentials stay in the Worker.
- Pagination reduces page scrolling, and long reports/history dialogs can scroll internally. Smaller windows may still require scrolling or zooming.
- Local tests: `node tests/owner-workspace.mjs` and `python3 tests/owner-history.py`. The latter exercises the SQL against SQLite; production D1 and Cloudflare need deployment verification.
