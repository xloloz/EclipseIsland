# Eclipse Island beta 6.1.8.48

- Online verification uses the authenticated licensing HTTPS Date header with at
  most 120 seconds of local clock skew. Signed offline authorization still uses
  strict issuance/expiry checks; a behind-the-server clock does not cache
  offline authorization. Existing TPM, challenge signatures, DPAPI, expiry and
  signed automatic updates remain required. Larger skew shows Date & time action.
- Automatic hardware readiness checks surface missing or outdated PawnIO. The
  optional installer is retrieved from the official version-pinned HTTPS source,
  Windows validates Authenticode and publisher, and setup is interactive with
  UAC. No installer runs for a mismatched signer; choose signed official edition.
  The existing CPU permission helper and new target-bound read-only ETW helper
  require user approval. Recheck sensors after setup; unsupported paths remain
  clearly unavailable. No driver, Windows security or anti-cheat bypass.
- Gaming visibility defaults on, is configurable in Automation, and uses the
  existing debounced game detection. Single screen hides, shortcut/tray overrides
  and manual hide are respected, restore when game closes. On multiple monitors
  attempts to move the visible island away from a detected game's main window
  without activation. Unrecognized games/window layouts require manual control.
- Local Spotify media and app-volume route works without a Premium OAuth session.
  Existing explicit audio preferences remain. No web browser/global audio volume
  changes; native metadata/transport availability and Spotify account limitations
  govern individual controls.
- Original widget hub: time/calendar, now playing, PC/gaming, weather,
  controls and updates. Reorder and show/hide in Modules; no additional telemetry
  or location requests unless existing preferences permit them.

Automated Windows CI must pass before a prerelease is published. Physical
Windows 10/11, multi-monitor, UAC, actual driver hardware and Free/Premium
Spotify account verification remain tester checklist items.
