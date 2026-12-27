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


## Expanded standalone feature plan
- Display: edge snapping, per-monitor positions, disconnected-monitor recovery, mixed-DPI tests.
- Smart Island: configurable context priority for music, games, downloads, hardware warnings and idle clock; never fabricate unavailable readings.
- PC Health: CPU/GPU/RAM/VRAM and storage health, temperature alerts with supported sensors, optional FPS provider.
- Audio: opt-in per-application mixer, preserve Spotify-only main volume; no Discord bot or activity integration.
- Downloads: supported provider adapters, show unavailable when no API exists.
- Notifications: local opt-in Windows notification history with privacy controls.
- Appearance: themes, opacity, borders, fonts, animation speeds and visualizer options.
- Shortcuts: configurable global hotkeys with conflict handling; no promise of exclusive-fullscreen overlays.
- File tray: local drag-and-drop references, no automatic file deletion or uploads.
- Network: throughput, configurable latency checks and connection alerts.
- Self-repair: signed component validation, safe dependency diagnostics and rollback; no unsigned automatic installers.
- Settings backup: versioned local export/import with validation, exclude secrets and machine-specific paths by default.
- All modules individually configurable, adaptive resource budgets, no telemetry by default. Gate signed beta publication on build and smoke tests; validate real hardware and rollback before stable release.


## Eclipse Intelligence — planned Alpha 8.6
- Offline rule-based diagnostics by default; optional local Ollama or user-configured cloud AI, disabled by default.
- Dedicated AI settings for provider, model, consent, data scope and gaming/battery resource limits.
- Explain hardware readings, integration errors, graphics settings and release notes; distinguish measured data from AI suggestions.
- Explicit approval before transmitting system information or applying changes; never collect credentials or personal files. Store provider credentials securely using Windows credential facilities, not plaintext settings.
- No bundled shared API key, mandatory subscription, automatic model downloads or unrestricted system commands.
- Preserve lightweight operation and existing monitoring milestones; validate core performance before enabling AI.

### Internet-assisted recommendations
- Optional OpenAI Responses web_search or Ollama web search API with user-provided credentials; offline fallback and manual official support links without AI credentials.
- Prioritize Microsoft Support, hardware vendor documentation and official game support. Display source links, retrieval date, evidence and uncertainty for each recommendation.
- Research only sanitized user-approved diagnostic summaries; never send raw logs, usernames, paths, credentials or device identifiers by default.
- Treat retrieved content as untrusted data, never execute commands from search results. Preview reversible changes and require explicit approval; no automatic driver installs or security changes.
- Reference: https://developers.openai.com/api/docs/guides/tools-web-search ; https://docs.ollama.com/capabilities/web-search ; https://support.microsoft.com/en-us/windows/experience/performance-optimization/tips-to-improve-pc-performance-in-windows


## Island and Control Center expansion
Reference: https://notchpixel.com/ (public feature descriptions only; original Eclipse implementation).
- Island: compact artwork/equalizer, hover card, icon navigation, adaptive gradient, waveform seek, quick controls; preserve Spotify-only volume and smooth fixed-window animation.
- Control Center modules: gaming metrics and profiles; hardware; network; media; intelligence; streaming; widgets; local clipboard and file shelf; notifications; reminders; launcher and capture.
- Later optional modules: paired phone remote and expiring local file transfer, desktop widgets, web drawer, coding agent status, taskbar and wallpaper customization. No Discord integration. Explicit opt-in for network listeners, clipboard capture and remote controls.
- Benchmark WPF idle/expanded/game workloads before considering DirectComposition or Skia migration; record CPU, working set, frame timing and gaming impact. No unmeasured performance claims.
- Gate beta publication on successful compilation, smoke tests and manual regression checks. Keep signed stable channel unchanged.

## Expanded modular development backlog
- Reliability: opt-in external watchdog with bounded restart, safe launch, module isolation, local crash history, rollback tests, configurable resource thresholds.
- Gaming: optional PresentMon-based frame-time monitoring, launcher, per-game profiles, temperature alerts, fullscreen detection.
- Intelligence: local hardware assessment, optional sourced online troubleshooting, driver version checks and game settings recommendations; no automatic driver changes.
- Automation: gaming, battery, music, night, idle and safe profiles with manual overrides.
- Customization: theme studio, widget manager, animation and island controls, profiles, extension permissions, import/export.
- Privacy: local diagnostics, consent for network access, reset and retention controls; no automatic telemetry.
- Acceptance: Windows build and smoke test, manual feature regression, low-end and gaming benchmarks before release. No claims of implemented functionality until tested.

## Security Center and owner authorization
- Owner identity: GitHub repository owner xloloz; official release authority remains in protected GitHub workflows and signing secrets, never distributed in the desktop executable.
- Future owner console: authenticate with GitHub using an approved OAuth flow and verify repository permissions server-side; signed short-lived scoped claims if a backend is introduced. No embedded owner password or client-only privilege checks.
- Beta access: explicit enrollment, separate signed channel, revocable authorization for restricted downloads if private distribution is required. Public releases are not access-controlled.
- Security Center: read-only Windows firewall profile status, Defender status and security history first. Later local user-confirmed elevated changes, with rollback and audit. No remote access to friends' machines or automatic security disabling.


## Alpha 8.10 — development scope
- Added kernel CPU and physical-memory usage sampling, bounded in-memory CPU/RAM graphs and separate Eclipse process usage.
- Adaptive activity now reduces polling on battery, with supported games, under sustained CPU/memory pressure, and in safe mode; no changes to Windows power plans or game settings.
- Corrected vertical scrollbar track bindings and stopped the seek timer when not dragging.
- CPU temperature and game FPS/frame time stay explicitly unavailable until a supported measured provider is implemented; do not substitute UI animation rates or ACPI thermal zones.
- Windows acceptance pending: compare CPU/RAM to Task Manager; verify graph gaps and safe mode; scroll the full settings and Control Center panes; validate Spotify seek/volume, gaming responsiveness and idle resource measurements.
- Do not publish to the automatic beta feed until the build and smoke test pass and manual Windows regression is accepted. Cloudflare and hosted owner authentication remain deferred.


## Alpha 8.11 — optional local telemetry adapters
- Read a user-selected PresentMon CSV using the documented MsBetweenPresents column. Show recent average presented FPS, mean interval and P95 interval for an exact process name and its dominant swap chain; this is not guaranteed displayed FPS or monitor refresh rate.
- Read a user-selected HWiNFO sensor CSV and require explicit selection of a Celsius-labelled sensor column, without guessing CPU sensor identity.
- Read only while the hardware page is visible, less frequently during gaming; pause in safe mode and mark stale captures. Local fixed drives only, bounded tail reads, no automatic collector install or network upload.
- Tested parser scenarios are part of smoke test; manually verify with live captures, multi-game capture, stopped log, and reconnect behavior on Windows before publishing. Existing signed automatic update channel is unchanged.
- PresentMon column documentation: https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md


### Owner license management inside Eclipse
- Separate owner page, authenticated using browser-based GitHub OAuth or Cloudflare Access with server-side owner allowlist and short-lived scoped sessions. No embedded administrator secret or trust in local UI flags.
- Server-side admin endpoints for listing redacted license records, creating cryptographically random keys (shown once), renewing expiry, revoking, and resetting device binding with generation increment. Use parameterized D1 queries, authorization on every request, rate limits and audit records.
- Create durations 1, 7, 30, 90, 365 days or custom expiry; renew from the later of current expiry or server time. Explicit confirmation for revocation and device reset. Do not silently un-revoke licenses on renewal.
- Existing signed offline grants may remain valid until expiry; disclose this limit. Never expose stored license hashes, signing keys or database credentials to clients.
- Gate release on authorization, expiry, renewal, revocation, replay and device-reset tests. Backend deployment and owner authentication are required before enabling mutation controls.

### Tester usernames
- Add a required username above the license key on first activation, with explicit notice that it is shared with the license administrator. Validate 3–32 characters (letters, digits, underscores, hyphens and periods).
- Send username over HTTPS as part of activation; bind it to the license record only after successful device proof. Store server-side with parameterized D1 queries. Existing licenses may add a username on next authenticated online activation.
- Display username, license ID, expiry, status and last successful verification in the authenticated Owner Center. Usernames are self-reported labels, not authentication or proof of identity. Do not expose full keys or collect unrelated personal information.
- Preserve the existing username on routine verification; changes require an authenticated device or owner action. Backend migration and integration tests required before making username mandatory.
