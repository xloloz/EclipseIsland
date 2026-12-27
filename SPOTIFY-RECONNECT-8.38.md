# Eclipse Island 6.1.8.38: Spotify reconnect

Reported symptom: after an Eclipse update, Spotify track metadata may remain available while direct volume reads are unavailable and the slider appears at zero.

- A healthy, authenticated local Spotify bridge now takes priority over a saved but unavailable official Spotify connection. A verified official local computer device remains the direct alternative.
- Retry the loopback listener after a missing token, temporary bind failure or closed connection; do not replace the stored token or reinstall/restart Spotify.
- Requery the authorized Spotify device when needed, refresh a rejected access token once and back off after rate limits. Explicit token revocation requires user reauthorization.
- Hide the unverified volume slider while connecting instead of representing unknown volume as zero. Restore actual verified volume on reconnect; discard pending commands on route changes.
- The bundled optional Spicetify extension times out stalled polls. Existing installed extensions remain protocol compatible and are not automatically reapplied.
- No changes to existing preference values, license policy, automatic beta reporting, permanent update target or signed manifest verification. Windows mixer fallback remains opt-in.

Regression coverage: local listener occupied-port recovery and restart, rejected token, stale command replay, mock official API refresh/device rediscovery/rate limiting/revoked authorization, and JavaScript timeout/retry fixtures. Physical Spotify playback, installed extension behavior and automatic update integration still require a tester PC.
