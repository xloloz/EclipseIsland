# Eclipse Island 6.1.8.40 — Owner Center
The desktop Settings and full Control Center share the new Owner navigation entry. It opens the existing private web Owner Center, which continues to enforce its own Cloudflare Access policy for all administrative actions.

## One-time server configuration (before signed publication)
1. In the existing private Owner Center, identify your own active device-bound license's database record ID. If needed, use the existing licensing D1 database to inspect the relevant record's ID, username and expiration only. Do not use or copy the license key, key hash, device key or an arbitrary username as the entitlement.
2. In the existing `eclipse-licensing` Worker, set the non-secret environment variable `OWNER_LICENSE_ID` to that exact record ID. Keep the existing DB, LICENSE_LIMITER, DIAGNOSTICS service binding, and OFFLINE_SIGNING_KEY untouched.
3. Deploy the updated `diagnostics/eclipse-licensing-worker.mjs` source to that Worker. Do not change the separate `eclipse-owner` Worker or bypass its Access policy.
4. After the current gaming tests finish, publish the signed 6.1.8.40 update. Launch online or verify the existing saved license under Security; the Owner entry will appear below Recovery. Friends' licenses do not receive this claim. If the claim is missing, the app is offline, or the license expires or fails verification, the entry is hidden. Periodic verification can remove the entry; an already signed-in browser session remains governed by Cloudflare Access.

The entitlement is a UI visibility hint, not an administrative authentication token. The publicly discoverable owner dashboard URL is protected by Cloudflare Access; the desktop does not embed owner credentials or allow admin operations directly. Username claims and offline authorization cannot grant the role. Existing diagnostics are unchanged.

## Validation
The mock Worker test includes explicit owner/non-owner IDs, unset configuration, invalid device proof, and confirms the offline authorization does not contain the owner claim. The Windows CI self-test checks the WPF navigation button's visibility and deselection behavior for regular, verified owner, and revoked/offline access. The full end-to-end deployment and actual owner license still require validation.
