# Eclipse Island 6.1.8.43 — Owner Center desktop OAuth

The previous embedded authentication could not complete Google's sign-in flow. Google requires a secure external browser for OAuth. Eclipse now uses Cloudflare Access Managed OAuth as a public native client: external browser, S256 PKCE, random state, an ephemeral IPv4 loopback callback, pinned team and exact application resource, then a token exchange. The token is sent only to the exact dashboard origin; external resources/navigation are blocked in the private WebView. The Windows DPAPI CurrentUser encrypted refresh session is renewed and rotated automatically. No password, browser cookie, client secret, email PIN or Cloudflare administrator API credential is saved. No changes to the existing Owner Only policy.

## Required one-time Cloudflare configuration
- Open Zero Trust > Access controls > Applications > Eclipse Owner Center > Additional settings > OAuth. Enable Managed OAuth and Save.
- If Cloudflare exposes dynamic client registration and redirect URI settings, allow public clients on 127.0.0.1 (loopback) for this app. Keep the exact existing owner-only authorization rule; do not add bypass, service-auth or public path exceptions.
- Keep a short access-token lifetime (15 minutes) with a reasonable owner-approved grant session duration (e.g. one week). Cloudflare controls grant expiry and policy reevaluation.
- If registration fails, verify that the team's Managed OAuth registration settings permit native loopback redirect URIs. Do not disable authentication or install an unprotected dashboard.

## Verify on Windows
1. Open Owner in Eclipse. Click Sign in securely. Complete Google authentication in your normal browser. The callback returns to Eclipse and the protected dashboard loads.
2. Switch tabs, close/reopen Control Center, restart Eclipse. Saved refresh grant must silently renew without reopening the browser while valid. A revoked/expired grant requires new sign-in.
3. Click Sign out. The local encrypted grant must be removed and the provider revocation attempted. A failed remote revoke is explicitly reported.
4. Non-owner/offline clients must not open the dashboard. External requests, OAuth redirects, plaintext credentials and spoofed callback state must be blocked.
5. If Managed OAuth is not enabled or registration is refused, native sign-in displays actionable setup guidance; the existing system-browser dashboard remains available.

Automated tests verify origin restrictions, callback state and duplicates, PKCE vector, synthetic DPAPI save/restore/forget, and the owner-navigation policy. Actual Google authentication and live Cloudflare configuration require the owner's device.

Sources: https://developers.google.com/identity/protocols/oauth2/policies ; https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/managed-oauth/ ; https://developers.cloudflare.com/cloudflare-one/access-controls/authenticate-agents/
