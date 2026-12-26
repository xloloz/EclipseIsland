# Standalone alpha test results

Build: 0b40a6c7c992db7903dc42b69f2f11e00e5a9705
GitHub Actions run: 51927233854 (successful build and smoke test).

User-reported Windows acceptance tests, 2026-12-26:
- Rainmeter completely closed: PASS
- Hide button: PASS
- Tray restore: PASS
- Complete exit: PASS
- Relaunch without Rainmeter: PASS

These results apply to the minimal alpha only. Media, gaming, signed automatic updates, migration and installer remain unverified and are required before stable release.

## Alpha 2.2
Commit: 26dc4124be812e25bf5962b1f250d84a9e95f069
Automated build passed; user confirmed smooth bubble animation on Windows. Preserve fixed outer bounds and soft easing in subsequent builds. Other Alpha 2.2 controls not independently reverified.
