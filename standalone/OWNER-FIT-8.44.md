# Owner dashboard adaptive fit — 6.1.8.44

The Owner Center now expands the Control Center to a monitor-aware size on its first activation and automatically fits the dashboard to the available WebView viewport. The fit option defaults on; clicking Fit toggles between automatic fitting and actual size. It measures only document geometry—not license keys, fields, tokens, or other page content—and adjusts browser zoom as new license rows render or the window is resized. The geometry timer stops when the Owner panel is hidden or closed.

The browser minimum zoom is 25%. If a very large record list cannot fit even at minimum zoom, scrolling remains available rather than hiding or clipping any controls. Use a larger window or actual size for legibility. Other settings panels keep their original opening dimensions unless the Owner tab expands an existing Control Center.

The saved Cloudflare OAuth session and protected exact-origin request handling from 8.43 are unchanged. No backend settings or Access policies are changed.

## Test
- Open the authenticated Owner panel and verify totals, create-license form and all current license rows are visible without vertical scrolling where they fit.
- Resize, maximize, restore and toggle Fit off/on; as rows load or are added, allow one to two seconds for reflow.
- Test a very long license list; no content should be inaccessible, even when minimum zoom is reached.
- Switch to another settings tab and back; verify no sign-in reset.
- Windows automated regression coverage includes zoom geometry, bounds, width and height overflow, resize recovery, existing OAuth and owner authorization tests. Real dashboard layout on the owner's monitor requires their live check.
