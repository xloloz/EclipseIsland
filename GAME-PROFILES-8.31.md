# Eclipse Island 6.1.8.31 — game profiles

- Automatic game discovery prioritizes the foreground game, retains the recognized process across alt-tab, and waits for two absent scans before clearing the dashboard target.
- The global gaming-reduction switch remains the master. Control Center → Automation → Game profiles stores a local per-executable reduction preference in the existing settings JSON.
- While gaming reduction is active, visual refresh and GPU reads are reduced while media metadata and volume control remain responsive. Independent battery, safe-mode and resource-pressure protections continue to apply.
- Ctrl+Alt+E toggles the gaming island using a standard Windows hotkey. It can be disabled in Automation; registration conflicts are reported. Exclusive fullscreen can cover an ordinary desktop overlay.
- Discovery uses known executable names and a limited foreground game-folder heuristic. Java processes and launchers/helpers are deliberately not assumed to be games. This is not universal detection and does not inject into games or modify game processes.
- The build workflow runs simulated foreground, background retention, exit, and preference-policy tests plus the existing Windows startup, gaming sensor, Spotify and update tests. Actual gameplay and keyboard testing on a user's Windows desktop are still required.
