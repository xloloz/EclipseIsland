# Owner Center — 6.1.8.42 beta

## What changed
- Selecting Owner in compact Settings opens the full embedded Control Center directly.
- A live WebView2 is retained while switching settings tabs, including an unfinished sign-in. It is disposed when the Control Center closes, the app closes or the verified online owner entitlement is lost.
- Each open uses the same Windows-user-local EclipseIsland/OwnerWebView profile as 8.41. WebView2 manages site cookies; Cloudflare controls validity and automatic session renewal. No password, OTP, token, cookie copying, client-side owner spoofing or administrative bypass is implemented. Password saving and general autofill are disabled.
- Reload navigates to the protected root with the existing profile. Sign out uses Cloudflare's official logout endpoint after confirmation (it may revoke sessions in other applications in the same Access team).
- Sign-in, access failure and unsupported identity-provider navigation have explicit status messages.

## Live Windows validation
1. Open Settings > Owner on an online, verified owner license. The embedded dashboard should open immediately. A first-time Cloudflare sign-in is required if no valid session is present.
2. Finish Cloudflare authentication inside Eclipse. Switch sections before and after sign-in and return to Owner. The live view and any active login should remain intact.
3. Close/reopen the full Control Center, then exit and relaunch Eclipse. With a still-valid Cloudflare session, the dashboard should load without manual sign-in.
4. Select Sign out and confirm. Reload, and confirm Cloudflare—not Eclipse—requests authentication when required. Test an expired/revoked session as well; sign-in must not be circumvented.
5. Verify with a regular tester license or offline entitlement: Owner must be hidden and its embedded browser unavailable.
6. Confirm external-browser fallback remains available if a login provider does not support embedding or WebView2 is unavailable.

A persistent WebView profile does not extend Cloudflare tokens. If sign-in is demanded on each restart, review the Access application's policy, global session duration and identity-provider behavior in Cloudflare. Do not disable authentication or store administrator credentials in the application.

References: https://developers.cloudflare.com/cloudflare-one/access-controls/access-settings/session-management/ and https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/authorization-cookie/
