# Eclipse Island 6.1.8.39 — gaming updates and launcher detection

## Update behavior
- Automatic checks and downloads continue while gaming if defer is disabled.
- Automatic installation no longer has an unconditional game-running veto.
- Immediate on + defer off permits verified in-place updates even during active gameplay. Immediate off still waits for five minutes of Windows inactivity. Auto-install off leaves a verified update ready for manual installation.
- Existing settings retain their values. The UI explains which switches govern timing.
- A serialized auto-install check avoids duplicate attempts. No game is closed by the updater. Signed manifest/hash checks and startup rollback remain intact.

## Detection
- Discover visible game windows in the foreground or background. Use Windows limited process-query access rather than opening game memory/modules. Keep the observed game across alt-tab and minimize.
- Recognize Steam library conventions on other drives and read bounded/cached appmanifest names. Read optional Epic game manifests and GOG game registry paths for custom installs.
- Recognize common game-specific install folders for the Xbox app, Epic, EA, Ubisoft, Battle.net, Rockstar, Riot, Amazon, GOG and itch.io; keep the existing known-process list. Launcher clients, redistributables, helper and anti-cheat processes do not qualify on their own.
- Display the local friendly game title and launcher where known. Automatic Gaming preview is enabled by default; opt out in Automation. Preview appears once per detected game for seven seconds, without activation, and respects explicitly hidden or expanded windows and safe mode. Ctrl+Alt+E remains available to pin/toggle Gaming.
- Profiles still use saved executable-name keys. Detection is best effort: custom directories, protected processes, Java clients and other nonstandard titles may require additional support. No game paths or titles are added to reporting.

Windows CI: game detection/launcher exclusion, alternate library and metadata fixtures, retention after minimizing, process-lifetime guard, exit debounce and all 32 automatic installation setting combinations. Actual game detection and update behavior still need validation on the tester PC.
