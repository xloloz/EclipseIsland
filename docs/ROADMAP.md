# Eclipse Island roadmap

## V6.1.0 — Standalone Premium Experience
- Prioritize native Windows executable independent of Rainmeter; require feature parity and migration tests before stable release.
- Add explicit Hide, Restart and Exit controls in the island and system tray; Exit stops only Eclipse-owned processes and suppresses automatic relaunch until explicitly started.
- Preserve signed updater trust and settings; migrate only Eclipse-owned Rainmeter skins after successful standalone installation. Never uninstall Rainmeter or unrelated skins automatically.
- Provide startup toggle, dedicated installer and uninstaller, and test clean installation on Windows without Rainmeter.
- Preserve existing features and settings; keep Discord diagnostics/activity removed.
- Refine music controls, album colors, compact visualizer and animations.
- Reduce idle polling and unnecessary helper processes.
- Check signed releases at startup and every 15 minutes; defer installation while gaming; prevent concurrent updates; retain last known good version; verify before cleanup.
- Test upgrade from 6.0.3, offline behavior, invalid signatures, failed installation, media controls and multi-monitor behavior on Windows before publishing.

## V6.2.0 — Smart Desktop
Supported Windows controls, audio device switching, notifications, clipboard history (opt-in, local), file tray and network monitoring.

## V6.3.0 — Gaming Pro
Frame-time and FPS telemetry, game profiles, session reports and reversible settings changes.

## V6.4.0 — Customization Studio
Themes, layout editor, per-monitor appearance and preset import/export.

## V7.0 — Standalone refinement
Prototype independent Windows application with tray exit, startup controls, native media integration, signed updates and migration from Rainmeter. Keep existing release channel working until parity is tested.

## Release gates
Never publish a version-only build as a feature release. Stage a complete installer ZIP, validate scripts and package, test on Windows, and retain signing verification. Automatic publishing is triggered by staged installer ZIP commits. Do not commit private keys.


## Alpha 8.5 — Smart PC Scanner
- Scan CPU, GPU, RAM, VRAM, storage, Windows, display and power capabilities locally on first launch; offer manual rescan.
- Default to automatic selection of Lightweight, Balanced or Performance profiles; allow persistent manual overrides.
- Adapt Eclipse animation frame rate, visual effects and polling frequency to hardware and runtime resource pressure, with hysteresis.
- Provide a dedicated Hardware & Performance settings section with detected specifications and unavailable sensor indicators.
- No telemetry, mandatory external utilities, BIOS changes, overclocking or unsafe system tweaks.
- Test on low-end, integrated-GPU and high-end systems before stable distribution. Depends on Alpha 8.4 settings and automation validation.
