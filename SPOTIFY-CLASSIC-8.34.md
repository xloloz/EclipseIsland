# Eclipse Island 6.1.8.34 — Classic music card
Restored the pre-8.33 two-line song and artist header. Removed the visible bridge/source status text, preserved the old control layout and adaptive artwork tint, and use a subtle neutral glass palette when there is no artwork. No change to the gaming panel, settings, installer, updater or license durations.

A bridge can report good volume and playback timing but only the generic title "Spotify". Eclipse now supplements a placeholder or incomplete title with fresh metadata from the one positively identified and compatible Spotify desktop session. Duration, metadata freshness and track matching prevent borrowing unrelated or stale cover art. Generic browser sessions and other players remain excluded. Existing bridge connections work with the new native fallback; the optionally installable bridge script additionally prefers valid player item metadata and ignores placeholder media-session reports. No Spotify restart or extension replacement is performed automatically.

Regression tests cover placeholder metadata, missing artists, stale/cross-source artwork, local bridge fixtures, the existing media selection policy and the installer.
